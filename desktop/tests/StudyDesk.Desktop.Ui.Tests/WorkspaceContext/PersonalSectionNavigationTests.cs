using System.IO;
using StudyDesk.Desktop.History;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Personal;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.WorkspaceContext;

/// <summary>Exercises the actual route selector and personal error boundary using callbacks that mutate section and note-feedback state.</summary>
public sealed class PersonalSectionNavigationTests
{
    /// <summary>A personal section change completes even when the retained note-save callback would reject an invalid draft.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InternalSectionChangeUsesNoNoteRouteAndRestoresThePriorTimer(bool timerWasEnabled)
    {
        using Routes routes = new() { TimerEnabled = timerWasEnabled, FailNoteSave = true };
        await routes.NavigateAsync(alreadyPersonal: true);
        Assert.Equal(PersonalSection.Exams, routes.PublishedSection);
        Assert.Equal(1, routes.PersonalReads);
        Assert.Equal(0, routes.NoteSaves);
        Assert.Equal(0, routes.NoteInitializations);
        Assert.Equal(0, routes.NoteReads);
        Assert.Equal(0, routes.NoteShows);
        Assert.Equal(0, routes.NoteFeedbackUpdates);
        Assert.Equal("Original unsaved-note feedback", routes.NoteFeedback);
        Assert.Equal(timerWasEnabled, routes.TimerEnabled);
        Assert.False(routes.Busy);
        Assert.Equal(1, routes.PauseDisposals);
    }

    /// <summary>The original entry from another surface still saves the note before initializing, reading and publishing personal data.</summary>
    [Fact]
    public async Task EntryFromNoteRetainsTheOriginalSaveSequence()
    {
        using Routes routes = new();
        await routes.NavigateAsync(alreadyPersonal: false);
        Assert.Equal("save,initialize,read,show", string.Join(',', routes.NoteFlow));
        Assert.Equal(1, routes.NoteSaves);
        Assert.Equal(1, routes.NoteInitializations);
        Assert.Equal(1, routes.NoteReads);
        Assert.Equal(1, routes.NoteShows);
        Assert.Equal(1, routes.NoteFeedbackUpdates);
        Assert.Equal("Saved note", routes.NoteFeedback);
        Assert.Equal(0, routes.PersonalReads);
        Assert.Equal(0, routes.PauseRequests);
    }

    /// <summary>A note-save failure on the preserved route cannot bypass the save safeguard by falling back to an internal section change.</summary>
    [Fact]
    public async Task EntryFromInvalidNoteKeepsTheOriginalFailureAndDoesNotPublish()
    {
        using Routes routes = new() { FailNoteSave = true };
        await routes.NavigateAsync(alreadyPersonal: false);
        Assert.Equal(1, routes.NoteSaves);
        Assert.Equal(0, routes.NoteInitializations);
        Assert.Equal(0, routes.NoteReads);
        Assert.Equal(0, routes.NoteShows);
        Assert.Equal(0, routes.PersonalReads);
        Assert.Equal("Note save failed", routes.NoteFeedback);
        Assert.Empty(routes.PersonalFailureKeys);
        Assert.Equal(PersonalSection.Tasks, routes.PublishedSection);
    }

    /// <summary>A delayed synchronization pause and prior note writer keep the old section visible until its complete read succeeds.</summary>
    [Fact]
    public async Task InternalSectionChangeWaitsForBothDrainsAndPublishesOnlyAfterTheRead()
    {
        using Routes routes = new();
        TaskCompletionSource<IDisposable> paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource readCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        routes.Pause = () => paused.Task;
        routes.PersonalRead = () => readCompleted.Task;
        await routes.NoteGate.WaitAsync();
        Task changing = routes.NavigateAsync(alreadyPersonal: true);
        Assert.True(routes.Busy);
        Assert.False(routes.TimerEnabled);
        Assert.Equal(PersonalSection.Tasks, routes.PublishedSection);
        paused.SetResult(routes.Lease);
        await routes.DrainStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, routes.PersonalReads);
        routes.NoteGate.Release();
        await routes.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(PersonalSection.Tasks, routes.PublishedSection);
        Assert.True(routes.Busy);
        readCompleted.SetResult();
        await changing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(PersonalSection.Exams, routes.PublishedSection);
        Assert.Equal(0, routes.NoteFeedbackUpdates);
        Assert.Equal(0, routes.NoteSaves);
        Assert.False(routes.Busy);
    }

    /// <summary>An expected personal failure reaches only its packaged personal message sink and never the actual note-feedback callback.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public async Task PersonalFailureUsesItsOwnFeedbackAndKeepsThePreviousSection(string language)
    {
        using Routes routes = new() { TimerEnabled = false, PersonalRead = () => Task.FromException(new IOException("Synthetic private diagnostic content.")) };
        await routes.NavigateAsync(alreadyPersonal: true);
        string key = Assert.Single(routes.PersonalFailureKeys);
        LocalizationService text = new(language);
        Assert.Equal("personal.operationFailed", key);
        Assert.DoesNotContain("[", text[key], StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic", text[key], StringComparison.Ordinal);
        Assert.Equal(0, routes.NoteFeedbackUpdates);
        Assert.Equal("Original unsaved-note feedback", routes.NoteFeedback);
        Assert.Equal(PersonalSection.Tasks, routes.PublishedSection);
        Assert.False(routes.TimerEnabled);
        Assert.False(routes.Busy);
        Assert.Equal(1, routes.PauseDisposals);
    }

    /// <summary>An invalidated context after pause cannot trigger a new read, section publication, note save or note feedback.</summary>
    [Fact]
    public async Task ContextChangeDuringThePausePreventsPublication()
    {
        using Routes routes = new();
        TaskCompletionSource<IDisposable> paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        routes.Pause = () => paused.Task;
        Task changing = routes.NavigateAsync(alreadyPersonal: true);
        routes.Current = false;
        paused.SetResult(routes.Lease);
        await changing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, routes.PersonalReads);
        Assert.Equal(0, routes.NoteSaves);
        Assert.Equal(0, routes.NoteFeedbackUpdates);
        Assert.Equal(PersonalSection.Tasks, routes.PublishedSection);
        Assert.False(routes.Busy);
        Assert.Equal(1, routes.PauseDisposals);
    }

    /// <summary>The dedicated expected-failure boundary does not swallow programming faults or leak the busy or pause lifetime.</summary>
    [Fact]
    public async Task UnexpectedFailuresPropagateAfterCleanupWithoutTouchingNoteFeedback()
    {
        using Routes routes = new() { PersonalRead = () => Task.FromException(new NotSupportedException("Synthetic unexpected failure.")) };
        await Assert.ThrowsAsync<NotSupportedException>(() => routes.NavigateAsync(alreadyPersonal: true));
        Assert.Empty(routes.PersonalFailureKeys);
        Assert.Equal(0, routes.NoteFeedbackUpdates);
        Assert.False(routes.Busy);
        Assert.Equal(1, routes.PauseDisposals);
    }

    private sealed class Routes : IDisposable
    {
        internal SemaphoreSlim NoteGate { get; } = new(1, 1);
        internal TaskCompletionSource DrainStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal IDisposable Lease { get; }
        internal Func<Task<IDisposable>> Pause { get; set; }
        internal Func<Task> PersonalRead { get; set; } = () => Task.CompletedTask;
        internal bool TimerEnabled { get; set; } = true;
        internal bool Busy { get; private set; }
        internal bool Current { get; set; } = true;
        internal bool FailNoteSave { get; set; }
        internal int NoteSaves { get; private set; }
        internal int NoteInitializations { get; private set; }
        internal int NoteReads { get; private set; }
        internal int NoteShows { get; private set; }
        internal int NoteFeedbackUpdates { get; private set; }
        internal int PersonalReads { get; private set; }
        internal int PauseRequests { get; private set; }
        internal int PauseDisposals { get; private set; }
        internal PersonalSection PublishedSection { get; private set; } = PersonalSection.Tasks;
        internal string NoteFeedback { get; private set; } = "Original unsaved-note feedback";
        internal List<string> NoteFlow { get; } = [];
        internal List<string> PersonalFailureKeys { get; } = [];
        internal Routes() { Lease = new CallbackLease(() => PauseDisposals++); Pause = () => Task.FromResult(Lease); }
        internal Task NavigateAsync(bool alreadyPersonal) => PersonalCommandEntrySequence.NavigateAsync(alreadyPersonal, RetainedNoteRouteAsync, ChangePersonalSectionAsync);
        private async Task RetainedNoteRouteAsync()
        {
            try
            {
                await PersonalRouteSequence.OpenAsync(() => Current,
                    () =>
                    {
                        NoteFlow.Add("save"); NoteSaves++;
                        if (FailNoteSave) { throw new IOException("Synthetic invalid note."); }
                        ReportNoteFeedback("Saved note");
                        return Task.CompletedTask;
                    },
                    () => { NoteFlow.Add("initialize"); NoteInitializations++; return Task.CompletedTask; },
                    () => { NoteFlow.Add("read"); NoteReads++; return Task.CompletedTask; },
                    () => { NoteFlow.Add("show"); NoteShows++; PublishedSection = PersonalSection.Exams; });
            }
            catch (IOException) { ReportNoteFeedback("Note save failed"); }
        }
        private Task ChangePersonalSectionAsync()
        {
            bool wasEnabled = TimerEnabled;
            return PersonalCommandEntrySequence.HandleFailureAsync(
                () => PersonalCommandEntrySequence.RunAsync(() => !Busy,
                    () => { Busy = true; TimerEnabled = false; },
                    () => { PauseRequests++; return Pause(); },
                    async () => { DrainStarted.TrySetResult(); await NoteGate.WaitAsync(); NoteGate.Release(); },
                    () => Current,
                    async () =>
                    {
                        PersonalReads++; ReadStarted.TrySetResult();
                        await PersonalRead();
                        if (Current) { PublishedSection = PersonalSection.Exams; }
                    },
                    () => TimerEnabled = RevisionHistoryEntryPolicy.ShouldResumeAutosave(wasEnabled, true, false, false, false),
                    () => Busy = false),
                error => error is IOException,
                key => PersonalFailureKeys.Add(key));
        }
        private void ReportNoteFeedback(string message) { NoteFeedbackUpdates++; NoteFeedback = message; }
        public void Dispose() => NoteGate.Dispose();
    }
    private sealed class CallbackLease(Action dispose) : IDisposable { public void Dispose() => dispose(); }
}
