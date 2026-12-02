using System.Globalization;
using System.IO;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.PersonalSync;

/// <summary>Checks original rejected proposal labels with packaged catalogs without constructing native controls or performing I/O.</summary>
public sealed class PersonalSyncIssueLabelTests
{
    private static readonly DateTimeOffset Original = new DateTimeOffset(2032, 3, 4, 5, 6, 7, TimeSpan.Zero).AddTicks(1234567);
    private static readonly Guid ItemId = new("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Device = new("22222222-2222-4222-8222-222222222222");
    private static readonly PersonalBinding Binding = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    /// <summary>Same-title completion and reopening remain individually identifiable as original rejected proposals.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void SameTitleCompletionAndReopeningShowTheirRealStateActionVersionAndUtc(string language)
    {
        LocalizationService text = new(language);
        PersonalTask completed = TaskSnapshot(PersonalTaskState.Completed, 12, Original);
        PersonalTask reopened = TaskSnapshot(PersonalTaskState.Open, 13, Original.AddTicks(1));
        PersonalSyncIssue first = Issue(completed, transition: new(new string('b', 64), TaskTransitionKind.Completed, completed.UpdatedAtUtc));
        PersonalSyncIssue second = Issue(reopened, outcome: "blocked", transition: new(new string('c', 64), TaskTransitionKind.Reopened, reopened.UpdatedAtUtc));
        string completeLabel = PersonalSyncPresentation.IssueLabel(first, text);
        string reopenLabel = PersonalSyncPresentation.IssueLabel(second, text);
        Assert.NotEqual(completeLabel, reopenLabel);
        Assert.StartsWith(completed.Title + Environment.NewLine, completeLabel, StringComparison.Ordinal);
        Assert.Contains(text["personalSync.issueLocalProposal"], completeLabel, StringComparison.Ordinal);
        Assert.Contains(text.Format("personalSync.issueState", text["personal.state.Completed"]), completeLabel, StringComparison.Ordinal);
        Assert.Contains(text.Format("personalSync.issueState", text["personal.state.Open"]), reopenLabel, StringComparison.Ordinal);
        Assert.Contains(text.Format("personalSync.historyOriginalAction", text["personal.transition.Completed"], Utc(completed.UpdatedAtUtc)), completeLabel, StringComparison.Ordinal);
        Assert.Contains(text.Format("personalSync.historyOriginalAction", text["personal.transition.Reopened"], Utc(reopened.UpdatedAtUtc)), reopenLabel, StringComparison.Ordinal);
        Assert.Contains(text.Format("personalSync.issueOriginalVersion", "12", Utc(completed.UpdatedAtUtc)), completeLabel, StringComparison.Ordinal);
        Assert.Contains(text.Format("personalSync.issueOriginalVersion", "13", Utc(reopened.UpdatedAtUtc)), reopenLabel, StringComparison.Ordinal);
        Assert.DoesNotContain(text["personalSync.historyAccepted"], completeLabel, StringComparison.Ordinal);
        Assert.DoesNotContain(text["personalSync.historyAccepted"], reopenLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("[personal", completeLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("[personal", reopenLabel, StringComparison.Ordinal);
    }

    /// <summary>A completed snapshot alone never invents a completion event for a save, seed, legacy copy or whole-head decision.</summary>
    [Theory]
    [InlineData("it", "writeRecord", "personalSync.historyEdit")]
    [InlineData("en", "writeRecord", "personalSync.historyEdit")]
    [InlineData("it", "seedRecord", "personalSync.historySeed")]
    [InlineData("en", "seedRecord", "personalSync.historySeed")]
    [InlineData("it", "importLegacyRevision", "personalSync.historyLegacy")]
    [InlineData("en", "importLegacyRevision", "personalSync.historyLegacy")]
    [InlineData("it", "resolveRecord", "personalSync.historyDecision")]
    [InlineData("en", "resolveRecord", "personalSync.historyDecision")]
    public void CompletedStateWithoutAnOriginalTransitionDoesNotBecomeAnAction(string language, string command, string commandKey)
    {
        LocalizationService text = new(language);
        PersonalSyncIssue issue = Issue(TaskSnapshot(PersonalTaskState.Completed, 8, Original), command: command);
        string label = PersonalSyncPresentation.IssueLabel(issue, text);
        Assert.Contains(text.Format("personalSync.issueState", text["personal.state.Completed"]), label, StringComparison.Ordinal);
        Assert.Contains(text[commandKey], label, StringComparison.Ordinal);
        Assert.DoesNotContain(text.Format("personalSync.historyOriginalAction", text["personal.transition.Completed"], Utc(Original)), label, StringComparison.Ordinal);
        Assert.DoesNotContain(text.Format("personalSync.historyOriginalAction", text["personal.transition.Reopened"], Utc(Original)), label, StringComparison.Ordinal);
        Assert.DoesNotContain(text["personalSync.historyAccepted"], label, StringComparison.Ordinal);
    }

    /// <summary>A retained legacy transition is labeled as an original action and retained provenance, not accepted history.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void ActualLegacyTransitionKeepsItsOriginalInstant(string language)
    {
        LocalizationService text = new(language);
        PersonalSyncIssue issue = Issue(TaskSnapshot(PersonalTaskState.Completed, 8, Original), command: "importLegacyRevision",
            transition: new(new string('b', 64), TaskTransitionKind.Completed, Original));
        string label = PersonalSyncPresentation.IssueLabel(issue, text);
        Assert.Contains(text["personalSync.historyLegacy"], label, StringComparison.Ordinal);
        Assert.Contains(text.Format("personalSync.historyOriginalAction", text["personal.transition.Completed"], Utc(Original)), label, StringComparison.Ordinal);
        Assert.DoesNotContain(text["personalSync.historyAccepted"], label, StringComparison.Ordinal);
    }

    /// <summary>Each rejected outcome and a pending explicit decision have dedicated localized labels without technical codes.</summary>
    [Theory]
    [InlineData("it", "conflict", "personalSync.issueReasonConflict")]
    [InlineData("en", "conflict", "personalSync.issueReasonConflict")]
    [InlineData("it", "blocked", "personalSync.issueReasonBlocked")]
    [InlineData("en", "blocked", "personalSync.issueReasonBlocked")]
    [InlineData("it", "invalid", "personalSync.issueReasonInvalid")]
    [InlineData("en", "invalid", "personalSync.issueReasonInvalid")]
    public void RejectionReasonAndPendingDecisionAreExplicitAndLocalized(string language, string outcome, string reasonKey)
    {
        LocalizationService text = new(language);
        PersonalSyncIssue issue = Issue(TaskSnapshot(PersonalTaskState.Open, 8, Original), outcome: outcome);
        string label = PersonalSyncPresentation.IssueLabel(issue, text);
        string pending = PersonalSyncPresentation.IssueLabel(issue with { DecisionPending = true }, text);
        Assert.Contains(text[reasonKey], label, StringComparison.Ordinal);
        Assert.DoesNotContain(text["personalSync.issuePending"], label, StringComparison.Ordinal);
        Assert.Equal(label + Environment.NewLine + text["personalSync.issuePending"], pending);
        Assert.DoesNotContain("[personal", pending, StringComparison.Ordinal);
    }

    /// <summary>The row uses the source local version and full original UTC precision, regardless of a different current remote record.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void OriginalProposalMetadataCannotBeReplacedByRemoteOrOperationIdentifiers(string language)
    {
        LocalizationService text = new(language);
        PersonalTask source = TaskSnapshot(PersonalTaskState.Open, long.MaxValue, Original);
        PersonalSyncIssue issue = Issue(source);
        string original = PersonalSyncPresentation.IssueLabel(issue, text);
        PersonalTask remote = source with { Title = "Different remote head", Version = 777, UpdatedAtUtc = Original.AddYears(1) };
        string rawRemote = PersonalSnapshotCodec.Encode(remote);
        PersonalRecord record = new(ItemId, PersonalItemKind.Task, 999, new string('d', 64), rawRemote,
            PersonalSnapshotCodec.StateSha256(PersonalItemKind.Task, rawRemote), remote.UpdatedAtUtc, Device, Guid.NewGuid());
        PersonalSyncIssue changedEnvelope = issue with
        {
            IssueId = Guid.NewGuid(),
            RemoteRecord = record,
            LocalOperation = issue.LocalOperation with { RevisionId = new string('e', 64), OperationDigest = new string('f', 64) },
        };
        Assert.Equal(original, PersonalSyncPresentation.IssueLabel(changedEnvelope, text));
        Assert.Contains(long.MaxValue.ToString(CultureInfo.InvariantCulture), original, StringComparison.Ordinal);
        Assert.Contains("2032-03-04T05:06:07.1234567+00:00", original, StringComparison.Ordinal);
        Assert.DoesNotContain(issue.OperationId.ToString("D"), original, StringComparison.Ordinal);
        Assert.DoesNotContain(issue.LocalOperation.RevisionId, original, StringComparison.Ordinal);
        Assert.DoesNotContain(issue.LocalOperation.OperationDigest, original, StringComparison.Ordinal);
    }

    /// <summary>Version alone distinguishes two saves at the same instant, and even maximum-length notes never enter the picker row.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void NotesAndRawJsonNeverEnterLabelsButDifferentSourceVersionsRemainDistinct(string language)
    {
        LocalizationService text = new(language);
        PersonalTask first = TaskSnapshot(PersonalTaskState.Open, 8, Original);
        PersonalTask second = first with { Version = 9 };
        string firstLabel = PersonalSyncPresentation.IssueLabel(Issue(first), text);
        Assert.NotEqual(firstLabel, PersonalSyncPresentation.IssueLabel(Issue(second), text));
        PersonalTask withNotes = first with { Notes = new string('N', 10_000) };
        Assert.Equal(firstLabel, PersonalSyncPresentation.IssueLabel(Issue(withNotes), text));
        Assert.DoesNotContain("\"updatedAtUtc\"", firstLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("\"snapshotJson\"", firstLabel, StringComparison.Ordinal);
    }

    /// <summary>Calendar and exam proposals retain their own kind facts without being labeled as task actions.</summary>
    [Theory]
    [InlineData("it", false)]
    [InlineData("en", false)]
    [InlineData("it", true)]
    [InlineData("en", true)]
    public void OtherPersonalKindsUseTheirOriginalTitleAndMetadata(string language, bool isExam)
    {
        LocalizationService text = new(language);
        IPersonalItem item = isExam
            ? new PersonalExam(ItemId, 1, 21, false, Original, "Synthetic exam", "Notes", 7.50m, ExamOutcome.Recognized, new(2032, 3, 1), 27, false, true)
            : new PersonalCalendarEvent(ItemId, 1, 21, false, Original, "Synthetic calendar", "Notes", new AllDaySchedule(new(2032, 3, 1), new(2032, 3, 3)), null, null);
        string label = PersonalSyncPresentation.IssueLabel(Issue(item), text);
        Assert.Contains(isExam ? "Synthetic exam" : "Synthetic calendar", label, StringComparison.Ordinal);
        Assert.Contains(text.Format("personalSync.issueOriginalVersion", "21", Utc(Original)), label, StringComparison.Ordinal);
        Assert.Contains(text["personalSync.historyEdit"], label, StringComparison.Ordinal);
        if (isExam) { Assert.Contains(text.Format("personalSync.issueState", text["personal.outcome.Recognized"]), label, StringComparison.Ordinal); }
        Assert.DoesNotContain(text.Format("personalSync.historyOriginalAction", text["personal.transition.Completed"], Utc(Original)), label, StringComparison.Ordinal);
    }

    /// <summary>A positive outcome or a mismatched issue identity is rejected instead of displaying a false local-rejection label.</summary>
    [Theory]
    [InlineData("accepted")]
    [InlineData("already_present")]
    [InlineData("unknown")]
    [InlineData("wrongItem")]
    public void InconsistentIssueMetadataDoesNotProduceAMisleadingRow(string variant)
    {
        PersonalSyncIssue issue = Issue(TaskSnapshot(PersonalTaskState.Open, 8, Original));
        issue = variant == "wrongItem" ? issue with { ItemId = Guid.NewGuid() } : issue with { Outcome = variant };
        Assert.Throws<InvalidDataException>(() => PersonalSyncPresentation.IssueLabel(issue, new("it")));
    }

    private static string Utc(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);
    private static PersonalTask TaskSnapshot(PersonalTaskState state, long version, DateTimeOffset at) =>
        new(ItemId, 1, version, false, at, "Same task title", "", TaskPriority.High, new(2032, 3, 5), state, state == PersonalTaskState.Completed ? at : null);

    private static PersonalSyncIssue Issue(IPersonalItem item, string command = "writeRecord", string outcome = "conflict", bool pending = false, PersonalTransition? transition = null)
    {
        PersonalItemKind kind = item switch
        {
            PersonalTask => PersonalItemKind.Task,
            PersonalExam => PersonalItemKind.Exam,
            PersonalCalendarEvent => PersonalItemKind.CalendarEvent,
            _ => throw new ArgumentException("Unsupported synthetic item.", nameof(item)),
        };
        string raw = PersonalSnapshotCodec.Encode(item);
        PersonalOperation operation = new(Guid.NewGuid(), Guid.NewGuid(), command, kind, item.Id, new string('a', 64), command == "importLegacyRevision" ? null : new(0, null), raw,
            transition, command == "writeRecord" ? "edit" : null,
            command == "importLegacyRevision" ? new(item.Version, item.UpdatedAtUtc, PersonalSyncWire.SnapshotSha256(raw)) : null,
            command == "resolveRecord" ? new(Guid.NewGuid(), new string('d', 64), Device, Guid.NewGuid(), new string('e', 64), PersonalSyncWire.SnapshotSha256(raw), "local") : null, "");
        operation = operation with { OperationDigest = PersonalSyncWire.OperationSha256(Binding, Device, operation) };
        return new(Guid.NewGuid(), item.Id, operation.OperationId, kind, outcome, operation, null, pending);
    }
}
