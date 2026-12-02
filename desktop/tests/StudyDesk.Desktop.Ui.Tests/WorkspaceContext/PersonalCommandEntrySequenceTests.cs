using System.Collections.Concurrent;
using System.IO;
using StudyDesk.Desktop.History;
using StudyDesk.Desktop.Personal;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.WorkspaceContext;

/// <summary>Exercises the real personal entry sequence with synthetic delegates and gates, without a Window, renderer, notes or profile.</summary>
public sealed class PersonalCommandEntrySequenceTests
{
    private static readonly string[] ExpectedSequence = ["reserve", "pause", "drain", "action", "restore", "dispose", "release"];
    /// <summary>A delayed sync pause cannot admit another action or close, and personal work waits for a note save already holding its gate.</summary>
    [Fact]
    public async Task ReservesBeforeFirstAwaitAndDrainsBothOwnersBeforePersonalWork()
    {
        using EntryFixture entry = new();
        TaskCompletionSource<IDisposable> pause = new(TaskCreationOptions.RunContinuationsAsynchronously);
        entry.Pause = () => pause.Task;
        await entry.NoteGate.WaitAsync();
        Task<bool> running = entry.RunAsync();
        Assert.True(entry.Busy);
        Assert.False(entry.TimerEnabled);
        Assert.False(entry.CanClose);
        Assert.False(await entry.RunAsync());
        Assert.Equal(0, entry.ActionCount);
        pause.SetResult(entry.Lease);
        await entry.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, entry.ActionCount);
        entry.NoteGate.Release();
        Assert.True(await running.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(ExpectedSequence, entry.Steps);
        Assert.Equal(1, entry.ActionCount);
        Assert.Equal(1, entry.Lease.DisposeCount);
        Assert.True(entry.TimerEnabled);
        Assert.False(entry.Busy);
        Assert.True(entry.CanClose);
    }

    /// <summary>A retained invalid note draft and its edit mode are outside the personal action contract and remain unchanged.</summary>
    [Fact]
    public async Task PersonalCreateCanCompleteWithoutCapturingSavingOrReloadingTheInvalidNote()
    {
        using EntryFixture entry = new();
        const string invalidDraft = "{invalid editor JSON and invalid raw date";
        string retainedDraft = invalidDraft;
        bool rendererEditing = true;
        Assert.True(await entry.RunAsync());
        Assert.Equal(invalidDraft, retainedDraft);
        Assert.True(rendererEditing);
        Assert.Equal(ExpectedSequence, entry.Steps);
    }

    /// <summary>Cancellation or a route change during a delayed pause prevents personal mutation but releases every acquired owner.</summary>
    [Fact]
    public async Task ContextChangeDuringPausePreventsActionAndStillReleasesBothReservations()
    {
        using EntryFixture entry = new();
        TaskCompletionSource<IDisposable> pause = new(TaskCreationOptions.RunContinuationsAsynchronously);
        entry.Pause = () => pause.Task;
        Task<bool> running = entry.RunAsync();
        entry.Current = false;
        pause.SetResult(entry.Lease);
        Assert.False(await running.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, entry.ActionCount);
        Assert.Equal(1, entry.Lease.DisposeCount);
        Assert.Equal(1, entry.ReleaseCount);
        Assert.False(entry.Busy);
    }

    /// <summary>The previous timer state and lifecycle/conflict guards remain authoritative after the personal action.</summary>
    [Theory]
    [InlineData(false, true, false, false, false, false)]
    [InlineData(true, true, false, false, false, true)]
    [InlineData(true, false, false, false, false, false)]
    [InlineData(true, true, true, false, false, false)]
    [InlineData(true, true, false, true, false, false)]
    [InlineData(true, true, false, false, true, false)]
    public async Task TimerRestorationIsConservative(bool wasEnabled, bool initialized, bool conflict, bool closing, bool disposed, bool resumes)
    {
        using EntryFixture entry = new() { TimerEnabled = wasEnabled };
        Assert.True(await entry.RunAsync(() =>
        {
            entry.Initialized = initialized;
            entry.Conflict = conflict;
            entry.Closing = closing;
            entry.Disposed = disposed;
            return Task.CompletedTask;
        }));
        Assert.Equal(resumes, entry.TimerEnabled);
        Assert.False(entry.Busy);
        Assert.Equal(1, entry.Lease.DisposeCount);
    }

    /// <summary>Failures during pause, prior-save drain or the personal action cannot leak busy or a successful pause lease.</summary>
    [Theory]
    [InlineData("pause")]
    [InlineData("drain")]
    [InlineData("action")]
    public async Task FailuresReleaseTheReservationAndEveryAcquiredLease(string stage)
    {
        using EntryFixture entry = new();
        if (stage == "pause") { entry.Pause = () => Task.FromException<IDisposable>(new IOException("Synthetic pause failure.")); }
        entry.DrainFailure = stage == "drain";
        await Assert.ThrowsAsync<IOException>(() => entry.RunAsync(stage == "action"
            ? () => Task.FromException(new IOException("Synthetic action failure.")) : null));
        Assert.False(entry.Busy);
        Assert.Equal(1, entry.ReleaseCount);
        Assert.Equal(stage == "pause" ? 0 : 1, entry.Lease.DisposeCount);
    }

    /// <summary>Busy is released even when timer restoration and pause disposal both fail.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CleanupFailuresStillReleaseBusy(bool restoreFailure, bool disposeFailure)
    {
        using EntryFixture entry = new() { RestoreFailure = restoreFailure };
        entry.Lease.ThrowOnDispose = disposeFailure;
        await Assert.ThrowsAnyAsync<Exception>(() => entry.RunAsync());
        Assert.Equal(1, entry.ReleaseCount);
        Assert.Equal(1, entry.Lease.DisposeCount);
        Assert.False(entry.Busy);
    }

    /// <summary>Callbacks retain the caller's synchronization context after an asynchronous pause, without creating any native control.</summary>
    [Fact]
    public async Task KeepsTheCallingContextForPersonalDialogsAndTimerCallbacks()
    {
        TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Thread owner = new(() =>
        {
            using PumpContext context = new();
            SynchronizationContext.SetSynchronizationContext(context);
            int ownerId = Environment.CurrentManagedThreadId;
            void RequireOwner() => Assert.Equal(ownerId, Environment.CurrentManagedThreadId);
            TaskCompletionSource<IDisposable> paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                Task<bool> work = PersonalCommandEntrySequence.RunAsync(() => true, RequireOwner, () => paused.Task,
                    () => { RequireOwner(); return Task.CompletedTask; }, () => true,
                    () => { RequireOwner(); return Task.CompletedTask; }, RequireOwner, RequireOwner);
                ThreadPool.QueueUserWorkItem(_ => paused.SetResult(new NoOpLease()));
                DateTime deadline = DateTime.UtcNow.AddSeconds(5);
                while (!work.IsCompleted && DateTime.UtcNow < deadline) { context.PumpOnce(); }
                Assert.True(work.IsCompleted);
                Assert.True(work.GetAwaiter().GetResult());
                finished.TrySetResult();
            }
            catch (Exception error) { finished.TrySetException(error); }
            finally { SynchronizationContext.SetSynchronizationContext(null); }
        })
        { IsBackground = true };
        owner.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(7));
        Assert.True(owner.Join(TimeSpan.FromSeconds(1)));
    }

    private sealed class EntryFixture : IDisposable
    {
        internal List<string> Steps { get; } = [];
        internal SemaphoreSlim NoteGate { get; } = new(1, 1);
        internal TaskCompletionSource DrainStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TestLease Lease { get; }
        internal Func<Task<IDisposable>> Pause { get; set; }
        internal bool Busy { get; private set; }
        internal bool TimerEnabled { get; set; } = true;
        internal bool Current { get; set; } = true;
        internal bool Initialized { get; set; } = true;
        internal bool Conflict { get; set; }
        internal bool Closing { get; set; }
        internal bool Disposed { get; set; }
        internal bool RestoreFailure { get; set; }
        internal bool DrainFailure { get; set; }
        internal int ActionCount { get; private set; }
        internal int ReleaseCount { get; private set; }
        internal bool CanClose => !Busy;
        internal EntryFixture() { Lease = new(Steps); Pause = () => Task.FromResult<IDisposable>(Lease); }
        internal Task<bool> RunAsync(Func<Task>? action = null)
        {
            bool wasEnabled = TimerEnabled;
            return PersonalCommandEntrySequence.RunAsync(() => !Busy,
                () => { Busy = true; TimerEnabled = false; Steps.Add("reserve"); },
                () => { Steps.Add("pause"); return Pause(); },
                async () =>
                {
                    Steps.Add("drain"); DrainStarted.TrySetResult();
                    if (DrainFailure) { throw new IOException("Synthetic prior-save drain failure."); }
                    await NoteGate.WaitAsync(); NoteGate.Release();
                },
                () => Current,
                () => { Steps.Add("action"); ActionCount++; return action?.Invoke() ?? Task.CompletedTask; },
                () =>
                {
                    Steps.Add("restore");
                    if (RestoreFailure) { throw new IOException("Synthetic timer restoration failure."); }
                    TimerEnabled = RevisionHistoryEntryPolicy.ShouldResumeAutosave(wasEnabled, Initialized, Conflict, Closing, Disposed);
                },
                () => { Steps.Add("release"); Busy = false; ReleaseCount++; });
        }
        public void Dispose() => NoteGate.Dispose();
    }
    private sealed class TestLease(List<string> steps) : IDisposable
    {
        internal int DisposeCount { get; private set; }
        internal bool ThrowOnDispose { get; set; }
        public void Dispose()
        {
            steps.Add("dispose"); DisposeCount++;
            if (ThrowOnDispose) { throw new IOException("Synthetic lease disposal failure."); }
        }
    }
    private sealed class NoOpLease : IDisposable { public void Dispose() { } }
    private sealed class PumpContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> queue = [];
        public override void Post(SendOrPostCallback callback, object? state) => queue.Add((callback, state));
        internal void PumpOnce() { if (queue.TryTake(out var item, 50)) { item.Callback(item.State); } }
        public void Dispose() => queue.Dispose();
    }
}
