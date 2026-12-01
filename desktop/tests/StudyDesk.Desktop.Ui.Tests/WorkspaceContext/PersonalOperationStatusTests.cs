using System.IO;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Personal;
using StudyDesk.Desktop.Synchronization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.WorkspaceContext;

/// <summary>Injects failures into the real personal sequence and status policy without native controls or note callbacks.</summary>
public sealed class PersonalOperationStatusTests
{
    private static readonly string[] FailedReadSequence = ["reserve", "write", "read", "failure", "restore", "dispose", "release", "report"];

    /// <summary>A successful mutation followed by a failed read cannot reuse an older synchronized confirmation after busy is released.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public async Task FailedReadInvalidatesStatusBeforeReleaseAndFreshReadPublishesActualPendingWork(string language)
    {
        StatusFixture fixture = new();
        Assert.Equal("personalSync.synchronized", fixture.Status);
        await fixture.RunReportedAsync(async () =>
        {
            fixture.Steps.Add("write");
            fixture.StoredPending++;
            await fixture.ReadAsync(fail: true);
        });
        Assert.Equal(FailedReadSequence, fixture.Steps);
        Assert.Equal(1, fixture.StoredPending);
        Assert.Equal(0, fixture.DisplayedPending);
        Assert.Equal("synchronized", fixture.DisplayedState);
        Assert.Equal("personalSync.needsRefresh", Assert.Single(fixture.ReleasedStatuses));
        Assert.Equal("personalSync.needsRefresh", fixture.RestoredStatus);
        Assert.Equal("personal.operationFailed", Assert.Single(fixture.PersonalFailureKeys));
        Assert.Equal("Original note feedback", fixture.NoteFeedback);
        LocalizationService text = new(language);
        Assert.DoesNotContain("[", text[fixture.Status], StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic", text[fixture.PersonalFailureKeys[0]], StringComparison.Ordinal);
        Assert.NotEqual(text["personalSync.synchronized"], text[fixture.Status]);
        Assert.NotEqual(text["personalSync.savedLocally"], text[fixture.Status]);
        await fixture.RunReportedAsync(() => fixture.ReadAsync(fail: false));
        Assert.Equal(1, fixture.DisplayedPending);
        Assert.Equal("pending", fixture.DisplayedState);
        Assert.Null(fixture.Notice);
        Assert.Equal("personalSync.pending", fixture.ReleasedStatuses[1]);
        Assert.Single(fixture.PersonalFailureKeys);
        Assert.False(fixture.Busy);
    }

    /// <summary>Every entry or cleanup failure reports uncertainty at most once while busy remains owned, before release publishes a status.</summary>
    [Theory]
    [InlineData("reserve")]
    [InlineData("pause")]
    [InlineData("drain")]
    [InlineData("current")]
    [InlineData("action")]
    [InlineData("restore")]
    [InlineData("dispose")]
    public async Task EntryAndCleanupFailuresInvalidateBeforeRelease(string stage)
    {
        bool busy = false;
        int failures = 0;
        int releases = 0;
        string? notice = null;
        string? retained = null;
        List<string> steps = [];
        void FailAt(string point)
        {
            steps.Add(point);
            if (stage == point) { throw new IOException("Synthetic operational failure."); }
        }
        await Assert.ThrowsAsync<IOException>(() => PersonalCommandEntrySequence.RunAsync(() => true,
            () => { busy = true; FailAt("reserve"); },
            () => { FailAt("pause"); return Task.FromResult<IDisposable>(new CallbackLease(() => FailAt("dispose"))); },
            () => { FailAt("drain"); return Task.CompletedTask; },
            () => { FailAt("current"); return true; },
            () => { FailAt("action"); return Task.CompletedTask; },
            () => FailAt("restore"),
            () =>
            {
                steps.Add("release");
                Assert.True(busy);
                Assert.Equal("personalSync.needsRefresh", PersonalSyncStatusPolicy.Select("synchronized", 0, 0, 0, 0, false, notice));
                busy = false;
                releases++;
            },
            () =>
            {
                Assert.True(busy);
                steps.Add("failure");
                failures++;
                PersonalSyncStatusPolicy.RequireRefresh(ref notice, ref retained);
            }));
        Assert.Equal(1, failures);
        Assert.Equal(1, releases);
        Assert.False(busy);
        Assert.True(steps.IndexOf("failure") < steps.IndexOf("release"));
        if (stage is not ("restore" or "dispose")) { Assert.True(steps.IndexOf("failure") < steps.IndexOf("restore")); }
    }

    /// <summary>Even a broken failure reporter cannot prevent restoration, pause disposal or release of the busy reservation.</summary>
    [Fact]
    public async Task ThrowingFailureCallbackStillReleasesEveryOwner()
    {
        int failures = 0;
        int restores = 0;
        int disposals = 0;
        int releases = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => PersonalCommandEntrySequence.RunAsync(() => true,
            () => { }, () => Task.FromResult<IDisposable>(new CallbackLease(() => disposals++)),
            () => Task.CompletedTask, () => true,
            () => Task.FromException(new IOException("Synthetic action failure.")),
            () => restores++, () => releases++,
            () => { failures++; throw new InvalidOperationException("Synthetic reporter failure."); }));
        Assert.Equal(1, failures);
        Assert.Equal(1, restores);
        Assert.Equal(1, disposals);
        Assert.Equal(1, releases);
    }

    /// <summary>A successful action does not introduce uncertainty or report an operational error.</summary>
    [Fact]
    public async Task SuccessfulReadLeavesTheFailureCallbackUnused()
    {
        StatusFixture fixture = new();
        await fixture.RunReportedAsync(() => fixture.ReadAsync(fail: false));
        Assert.Equal("personalSync.synchronized", Assert.Single(fixture.ReleasedStatuses));
        Assert.DoesNotContain("failure", fixture.Steps);
        Assert.Empty(fixture.PersonalFailureKeys);
    }

    private sealed class StatusFixture
    {
        internal List<string> Steps { get; } = [];
        internal List<string> ReleasedStatuses { get; } = [];
        internal List<string> PersonalFailureKeys { get; } = [];
        internal bool Busy { get; private set; }
        internal int StoredPending { get; set; }
        internal int DisplayedPending { get; private set; }
        internal string DisplayedState { get; private set; } = "synchronized";
        internal string? Notice;
        private string? retainedNotice;
        internal string? RestoredStatus { get; private set; }
        internal string NoteFeedback { get; } = "Original note feedback";
        internal string Status => PersonalSyncStatusPolicy.Select(DisplayedState, DisplayedPending, 0, 0, 0, false, Notice);
        internal async Task ReadAsync(bool fail)
        {
            Steps.Add("read");
            await Task.Yield();
            if (fail) { throw new IOException("Synthetic private diagnostic content."); }
            DisplayedPending = StoredPending;
            DisplayedState = StoredPending == 0 ? "synchronized" : "pending";
            PersonalSyncStatusPolicy.CompleteRead(ref Notice, ref retainedNotice);
        }
        internal Task RunReportedAsync(Func<Task> action) => PersonalCommandEntrySequence.HandleFailureAsync(
            () => PersonalCommandEntrySequence.RunAsync(() => !Busy,
                () => { Busy = true; Steps.Add("reserve"); },
                () => Task.FromResult<IDisposable>(new CallbackLease(() => Steps.Add("dispose"))),
                () => Task.CompletedTask, () => true, action,
                () => { Steps.Add("restore"); RestoredStatus = Status; },
                () => { Steps.Add("release"); Busy = false; ReleasedStatuses.Add(Status); },
                () => { Assert.True(Busy); Steps.Add("failure"); PersonalSyncStatusPolicy.RequireRefresh(ref Notice, ref retainedNotice); }),
            error => error is IOException,
            key => { Steps.Add("report"); PersonalFailureKeys.Add(key); });
    }
    private sealed class CallbackLease(Action dispose) : IDisposable { public void Dispose() => dispose(); }
}
