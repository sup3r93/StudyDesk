using System.IO;
using StudyDesk.Desktop.Synchronization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.PersonalSync;

/// <summary>Exercises real asynchronous reservations and draining without a Window, dispatcher, browser or store.</summary>
public sealed class PersonalSyncCoordinatorTests
{
    /// <summary>Reserves immediately and waits for real work that does not respond to cancellation.</summary>
    [Fact]
    public async Task PauseBlocksBeforeAwaitAndWaitsForTheOriginalIgnoredCancellation()
    {
        await using PersonalSyncCoordinator coordinator = new();
        TaskCompletionSource finish = NewCompletion();
        CancellationToken observed = default;
        Task<bool> running = coordinator.TryRunAsync(async token => { observed = token; await finish.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None); });
        Task<IDisposable> pausing = coordinator.PauseAsync();
        Assert.True(coordinator.IsPaused);
        Assert.True(observed.IsCancellationRequested);
        Assert.False(pausing.IsCompleted);
        Assert.False(await coordinator.TryRunAsync(_ => throw new Xunit.Sdk.XunitException("A paused cycle cannot start.")));
        finish.SetResult();
        Assert.True(await running);
        using (await pausing) { Assert.False(await coordinator.TryRunAsync(_ => Task.CompletedTask)); }
        Assert.True(await coordinator.TryRunAsync(_ => Task.CompletedTask));
    }

    /// <summary>Keeps work paused until every independent modal lease has been released.</summary>
    [Fact]
    public async Task NestedPauseLeasesRequireBothReleasesAndAreIdempotent()
    {
        await using PersonalSyncCoordinator coordinator = new();
        IDisposable backup = await coordinator.PauseAsync();
        IDisposable modal = await coordinator.PauseAsync();
        backup.Dispose();
        backup.Dispose();
        Assert.False(await coordinator.TryRunAsync(_ => Task.CompletedTask));
        modal.Dispose();
        Assert.True(await coordinator.TryRunAsync(_ => Task.CompletedTask));
    }

    /// <summary>Prevents shutdown from disposing beneath a still-running original operation.</summary>
    [Fact]
    public async Task StopRejectsNewWorkAndCannotDisposeBeneathAnIgnoredCancellation()
    {
        PersonalSyncCoordinator coordinator = new();
        TaskCompletionSource finish = NewCompletion();
        Task<bool> running = coordinator.TryRunAsync(_ => finish.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        Task closing = coordinator.StopAsync();
        Assert.True(coordinator.IsStopping);
        Assert.True(coordinator.IsRunning);
        Assert.False(closing.IsCompleted);
        Assert.False(await coordinator.TryRunAsync(_ => Task.CompletedTask));
        finish.SetResult();
        await closing;
        Assert.True(await running);
        await coordinator.DisposeAsync();
        Assert.False(await coordinator.TryRunAsync(_ => Task.CompletedTask));
    }

    /// <summary>Retains the operation failure while allowing a completed native pause barrier.</summary>
    [Fact]
    public async Task OriginalFailureReachesItsCallerAndStillCompletesThePauseDrain()
    {
        await using PersonalSyncCoordinator coordinator = new();
        TaskCompletionSource finish = NewCompletion();
        Task<bool> running = coordinator.TryRunAsync(async _ => { await finish.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None); throw new InvalidDataException("Synthetic rejected response."); });
        Task<IDisposable> pausing = coordinator.PauseAsync();
        finish.SetResult();
        await Assert.ThrowsAsync<InvalidDataException>(() => running);
        using (await pausing) { Assert.False(coordinator.IsRunning); }
        Assert.True(await coordinator.TryRunAsync(_ => Task.CompletedTask));
    }

    /// <summary>Distinguishes a cancellation request from the actual end of work.</summary>
    [Fact]
    public async Task CancelDrainsWithoutPublishingAnEarlyCompletion()
    {
        await using PersonalSyncCoordinator coordinator = new();
        TaskCompletionSource finish = NewCompletion();
        CancellationToken observed = default;
        Task<bool> running = coordinator.TryRunAsync(async token => { observed = token; await finish.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None); token.ThrowIfCancellationRequested(); });
        Task cancelling = coordinator.CancelAsync();
        Assert.True(observed.IsCancellationRequested);
        Assert.False(cancelling.IsCompleted);
        Assert.True(coordinator.IsRunning);
        finish.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        await cancelling;
        Assert.True(await coordinator.TryRunAsync(_ => Task.CompletedTask));
    }

    /// <summary>Prevents overlapping personal cycles from starting concurrent store operations.</summary>
    [Fact]
    public async Task ConcurrentRequestCannotRunASecondCycle()
    {
        await using PersonalSyncCoordinator coordinator = new();
        TaskCompletionSource finish = NewCompletion();
        Task<bool> running = coordinator.TryRunAsync(_ => finish.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        Assert.False(await coordinator.TryRunAsync(_ => throw new Xunit.Sdk.XunitException("Concurrent work cannot start.")));
        finish.SetResult();
        Assert.True(await running);
    }

    /// <summary>Rejects host disposal until its original personal cycle has finished.</summary>
    [Fact]
    public async Task SynchronousDisposalRequiresTheOriginalCycleToBeDrained()
    {
        await using PersonalSyncCoordinator coordinator = new();
        TaskCompletionSource finish = NewCompletion();
        Task<bool> running = coordinator.TryRunAsync(_ => finish.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        Assert.Throws<InvalidOperationException>(() => coordinator.CompleteIdleShutdown());
        finish.SetResult();
        Assert.True(await running);
        coordinator.CompleteIdleShutdown();
        Assert.False(await coordinator.TryRunAsync(_ => Task.CompletedTask));
    }

    /// <summary>Lets the original task finish while its callback remains owned, blocking new cycles and every concurrent shutdown barrier.</summary>
    [Fact]
    public async Task LateCancellationCallbackRemainsOwnedAcrossNaturalFinishAndRepeatedBarriers()
    {
        await using PersonalSyncCoordinator coordinator = new();
        using ManualResetEventSlim releaseCallback = new(false);
        TaskCompletionSource callbackStarted = NewCompletion();
        TaskCompletionSource finishOperation = NewCompletion();
        CancellationTokenRegistration registration = default;
        Task<bool>? running = null;
        running = coordinator.TryRunAsync(async token =>
        {
            registration = token.Register(() =>
            {
                callbackStarted.TrySetResult();
                WaitForOriginalTask(running);
                if (!releaseCallback.Wait(TimeSpan.FromSeconds(5), CancellationToken.None)) { throw new TimeoutException("The synthetic callback was not released."); }
            });
            await finishOperation.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        });
        Task cancelling = coordinator.CancelAsync();
        Task stopping = Task.CompletedTask;
        Task<IDisposable>? pausing = null;
        try
        {
            await callbackStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            finishOperation.SetResult();
            Assert.True(await running.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
            Assert.True(coordinator.IsRunning);
            Assert.False(cancelling.IsCompleted);
            Assert.False(await coordinator.TryRunAsync(_ => Task.CompletedTask));
            stopping = coordinator.StopAsync();
            pausing = coordinator.PauseAsync();
            Assert.False(stopping.IsCompleted);
            Assert.False(pausing.IsCompleted);
        }
        finally
        {
            releaseCallback.Set();
            finishOperation.TrySetResult();
            await cancelling;
            await stopping;
            if (pausing is not null) { (await pausing).Dispose(); }
            registration.Dispose();
        }
        Assert.False(coordinator.IsRunning);
        coordinator.CompleteIdleShutdown();
    }

    private static void WaitForOriginalTask(Task? operation)
    {
        if (operation is null) { throw new InvalidOperationException("The original synthetic operation was not published."); }
        operation.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).GetAwaiter().GetResult();
    }

    private static TaskCompletionSource NewCompletion() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
