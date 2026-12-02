using StudyDesk.Desktop.Synchronization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.PersonalSync;

/// <summary>Protects status claims when durable work changes after an older confirmation or an explicit decision.</summary>
public sealed class PersonalSyncStatusPolicyTests
{
    /// <summary>Keeps newer local and provenance work pending after an older center confirmation.</summary>
    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 0, 1)]
    public void OlderConfirmationCannotHideNewHeadOrHistoricalWork(int pending, int frozen, int history)
    {
        Assert.Equal("personalSync.pending", PersonalSyncStatusPolicy.Select("synchronized", pending, frozen, 0, history, false, null));
    }

    /// <summary>Labels a saved decision pending until the center accepts its new operation.</summary>
    [Fact]
    public void SavingAnExplicitChoiceIsNotAServerAcknowledgement()
    {
        Assert.Equal("personalSync.pending", PersonalSyncStatusPolicy.Select("synchronized", 0, 0, 0, 0, false, "personalSync.choicePending"));
    }

    /// <summary>Keeps durable local storage distinct from a failed or mismatched transfer.</summary>
    [Fact]
    public void FailedAttemptKeepsLocalPersistenceDistinctFromCurrentSynchronization()
    {
        Assert.Equal("personalSync.savedLocally", PersonalSyncStatusPolicy.Select("synchronized", 0, 0, 0, 0, false, "personalSync.offline"));
        Assert.Equal("personalSync.associationChanged", PersonalSyncStatusPolicy.Select("synchronized", 0, 0, 0, 0, false, "personalSync.associationChanged"));
    }
    /// <summary>Uncertainty overrides cached confirmations, pending counts and running state without asserting that a write succeeded.</summary>
    [Theory]
    [InlineData("synchronized", 0, false)]
    [InlineData("pending", 1, false)]
    [InlineData("conflict", 0, false)]
    [InlineData("synchronized", 0, true)]
    public void FailedLocalOperationNeedsVerification(string state, int pending, bool running)
    {
        Assert.Equal("personalSync.needsRefresh", PersonalSyncStatusPolicy.Select(state, pending, 0, 0, 0, running, "personalSync.needsRefresh"));
    }

    /// <summary>Repeated failures retain the original notice until a complete read clears only the uncertainty marker.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("personalSync.offline")]
    [InlineData("personalSync.associationChanged")]
    public void SuccessfulReadRestoresTheOriginalNoticeAfterRepeatedErrors(string? original)
    {
        string? notice = original;
        string? retained = null;
        PersonalSyncStatusPolicy.RequireRefresh(ref notice, ref retained);
        PersonalSyncStatusPolicy.RequireRefresh(ref notice, ref retained);
        Assert.Equal("personalSync.needsRefresh", notice);
        Assert.Equal(original, retained);
        PersonalSyncStatusPolicy.CompleteRead(ref notice, ref retained);
        Assert.Equal(original, notice);
        Assert.Null(retained);
    }

    /// <summary>A more recent association or transport result is not erased by completion of a later local read.</summary>
    [Theory]
    [InlineData("personalSync.associationChanged")]
    [InlineData("personalSync.offline")]
    public void SuccessfulReadPreservesANewerNotice(string newer)
    {
        string? notice = "personalSync.pending";
        string? retained = null;
        PersonalSyncStatusPolicy.RequireRefresh(ref notice, ref retained);
        notice = newer;
        PersonalSyncStatusPolicy.CompleteRead(ref notice, ref retained);
        Assert.Equal(newer, notice);
        Assert.Null(retained);
    }
}
