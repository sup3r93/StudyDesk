using System.Security.Cryptography;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.PersonalSync;

/// <summary>Checks real wire history facts remain distinguished from invented task actions in the center browser.</summary>
public sealed class PersonalSyncHistoryPresentationTests
{
    /// <summary>An accepted whole-record decision has its own provenance and may show open state without a reopening event.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void WholeRecordDecisionIsNotPresentedAsATaskTransition(string language)
    {
        LocalizationService text = new(language);
        Fixture fixture = new();
        PersonalOperation operation = fixture.Operation("resolveRecord", PersonalTaskState.Open);
        PersonalRecord record = fixture.Record(operation);
        PersonalHistoryEntry entry = new("accepted", fixture.Device, operation.OperationId, operation.OperationDigest, operation, record, null, fixture.Recorded);
        PersonalHistoryRow row = PersonalSyncHistoryPresentation.Create(fixture.Binding, entry, text);
        Assert.Contains(text["personalSync.historyDecision"], row.Label, StringComparison.Ordinal);
        Assert.Contains(text["personalSync.historyAccepted"], row.Label, StringComparison.Ordinal);
        Assert.Contains(text["personalSync.historyNoTaskAction"], row.Detail, StringComparison.Ordinal);
        Assert.Contains(text["personal.state.Open"], row.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(text["personal.transition.Completed"], row.Label, StringComparison.Ordinal);
        Assert.DoesNotContain(text["personal.transition.Reopened"], row.Label, StringComparison.Ordinal);
    }

    /// <summary>A rejected completion retains its original instant and recovery classification instead of becoming accepted history.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void RejectedCompletionRetainsItsOwnCategoryAndOriginalTime(string language)
    {
        LocalizationService text = new(language);
        Fixture fixture = new();
        PersonalOperation operation = fixture.Operation("writeRecord", PersonalTaskState.Completed);
        PersonalHistoryEntry entry = new("recovery", fixture.Device, operation.OperationId, operation.OperationDigest, operation, null, null, fixture.Recorded);
        PersonalHistoryRow row = PersonalSyncHistoryPresentation.Create(fixture.Binding, entry, text);
        Assert.Contains(text["personalSync.historyRecovery"], row.Label, StringComparison.Ordinal);
        Assert.DoesNotContain(text["personalSync.historyAccepted"], row.Label, StringComparison.Ordinal);
        Assert.Contains("2032-03-04 05:06:07Z", row.Detail, StringComparison.Ordinal);
        Assert.Contains("2032-03-04 05:16:07Z", row.Detail, StringComparison.Ordinal);
    }

    private sealed class Fixture
    {
        internal PersonalBinding Binding { get; } = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        internal Guid Device { get; } = Guid.NewGuid();
        internal DateTimeOffset Recorded { get; } = new(2032, 3, 4, 5, 16, 7, TimeSpan.Zero);
        internal PersonalOperation Operation(string command, PersonalTaskState state)
        {
            DateTimeOffset original = new(2032, 3, 4, 5, 6, 7, TimeSpan.Zero);
            PersonalTask task = new(Guid.NewGuid(), 1, 3, false, original, "Synthetic history", "Original retained notes", TaskPriority.None, null, state,
                state == PersonalTaskState.Completed ? original : null);
            string snapshot = PersonalSnapshotCodec.Encode(task);
            PersonalOperation operation = new(Guid.NewGuid(), Guid.NewGuid(), command, PersonalItemKind.Task, task.Id, Hash(), new(2, null), snapshot,
                command == "writeRecord" ? new(Hash(), TaskTransitionKind.Completed, original) : null,
                command == "writeRecord" ? "edit" : null, null,
                command == "resolveRecord" ? new(Guid.NewGuid(), Hash(), Device, Guid.NewGuid(), Hash(), PersonalSyncWire.SnapshotSha256(snapshot), "local") : null, "");
            return operation with { OperationDigest = PersonalSyncWire.OperationSha256(Binding, Device, operation) };
        }
        internal PersonalRecord Record(PersonalOperation operation) => new(operation.ItemId, operation.Kind, 3, operation.RevisionId,
            operation.SnapshotJson, PersonalSnapshotCodec.StateSha256(operation.Kind, operation.SnapshotJson), Recorded, Device, operation.ReplicaId);
        private static string Hash() => Convert.ToHexStringLower(SHA256.HashData(Guid.NewGuid().ToByteArray()));
    }
}
