using System.Security.Cryptography;
using System.Text;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Server.Api.Tests.Personal;

/// <summary>Checks untrusted wire boundaries independently from storage and HTTP authorization.</summary>
public sealed class PersonalWireContractTests
{
    /// <summary>Null collection constructor inputs fail as content-free protocol errors for every paged message shape.</summary>
    [Theory]
    [InlineData("push")]
    [InlineData("receipts")]
    [InlineData("snapshot")]
    [InlineData("changes")]
    [InlineData("history")]
    public void NullCollectionsAreUniformProtocolFailures(string kind)
    {
        string binding = Encoding.UTF8.GetString(PersonalSyncWire.Serialize(Binding()));
        string device = Guid.NewGuid().ToString("D");
        byte[] bytes = Encoding.UTF8.GetBytes(kind switch
        {
            "push" => "{\"binding\":" + binding + ",\"expectedDeviceId\":\"" + device + "\",\"operations\":null}",
            "receipts" => "{\"binding\":" + binding + ",\"authenticatedDeviceId\":\"" + device + "\",\"cursor\":0,\"receipts\":null}",
            "snapshot" => "{\"binding\":" + binding + ",\"cursor\":0,\"offset\":0,\"nextOffset\":null,\"entries\":null}",
            "changes" => "{\"binding\":" + binding + ",\"throughCursor\":0,\"nextAfterCursor\":null,\"changes\":null}",
            _ => "{\"binding\":" + binding + ",\"throughCursor\":0,\"nextBeforeCursor\":null,\"entries\":null}",
        });
        InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
        {
            _ = kind switch
            {
                "push" => (object)PersonalSyncWire.Deserialize<PersonalPushRequest>(bytes),
                "receipts" => PersonalSyncWire.Deserialize<PersonalPushResponse>(bytes),
                "snapshot" => PersonalSyncWire.Deserialize<PersonalSnapshotChunk>(bytes),
                "changes" => PersonalSyncWire.Deserialize<PersonalChanges>(bytes),
                _ => PersonalSyncWire.Deserialize<PersonalHistoryPage>(bytes),
            };
        });
        Assert.Equal("The personal sync message is invalid.", error.Message);
    }

    /// <summary>Unknown and duplicate fields and noncanonical GUID spelling cannot silently select another grammar.</summary>
    [Fact]
    public void UnknownDuplicateAndNoncanonicalIdentifiersAreRejected()
    {
        PersonalBinding binding = Binding();
        string json = Encoding.UTF8.GetString(PersonalSyncWire.Serialize(binding));
        string[] invalid = [json.Insert(1, "\"future\":1,"), json.Insert(1, "\"serverId\":\"" + binding.ServerId.ToString("D") + "\","),
            json.Replace(binding.ServerId.ToString("D"), binding.ServerId.ToString("N"), StringComparison.Ordinal)];
        foreach (string value in invalid)
        { Assert.Throws<InvalidDataException>(() => PersonalSyncWire.Deserialize<PersonalBinding>(Encoding.UTF8.GetBytes(value))); }
    }

    /// <summary>The operation digest binds exact raw text, every operation field, credential and archive generation independently from state equality.</summary>
    [Fact]
    public void RawOperationIdentityIsStricterThanStateEquality()
    {
        PersonalBinding binding = Binding(); Guid device = Guid.NewGuid();
        PersonalOperation operation = Operation();
        string digest = PersonalSyncWire.OperationSha256(binding, device, operation);
        PersonalOperation spaced = operation with { SnapshotJson = " " + operation.SnapshotJson };
        Assert.Equal(PersonalSnapshotCodec.StateSha256(operation.Kind, operation.SnapshotJson), PersonalSnapshotCodec.StateSha256(spaced.Kind, spaced.SnapshotJson));
        Assert.NotEqual(digest, PersonalSyncWire.OperationSha256(binding, device, spaced));
        Assert.NotEqual(digest, PersonalSyncWire.OperationSha256(binding, Guid.NewGuid(), operation));
        Assert.NotEqual(digest, PersonalSyncWire.OperationSha256(binding with { PersonalGeneration = Guid.NewGuid() }, device, operation));
        Assert.Equal(digest, PersonalSyncWire.OperationSha256(binding, device, operation with { OperationDigest = "ignored digest field" }));
    }

    /// <summary>Caller-owned list changes cannot mutate an already frozen request or a downloaded result.</summary>
    [Fact]
    public void CollectionInputsAreCopiedBeforeFreeze()
    {
        List<PersonalOperation> operations = [Operation()];
        PersonalPushRequest request = new(Binding(), Guid.NewGuid(), operations);
        operations.Clear(); Assert.Single(request.Operations);
        List<PersonalSnapshotEntry> entries = [];
        PersonalSnapshotChunk chunk = new(Binding(), 0, 0, null, entries);
        entries.Add(new("malformed", null, null)); Assert.Empty(chunk.Entries);
    }

    /// <summary>Legacy deduplication is the sole positive no-head result and must never look like accepted current state.</summary>
    [Fact]
    public void PositiveNoHeadReceiptRequiresExplicitLegacyMeaning()
    {
        PersonalReceipt receipt = new(Binding(), Guid.NewGuid(), Guid.NewGuid(), HashId(), "already_present", "legacy_already_present", null, null, null);
        PersonalSyncValidation.ValidateReceipt(receipt);
        Assert.Throws<InvalidDataException>(() => PersonalSyncValidation.ValidateReceipt(receipt with { Code = "ok" }));
        Assert.Throws<InvalidDataException>(() => PersonalSyncValidation.ValidateReceipt(receipt with { ResultServerVersion = 1 }));
        Assert.Throws<InvalidDataException>(() => PersonalSyncValidation.ValidateReceipt(receipt with { CommitCursor = 1 }));
        Assert.Throws<InvalidDataException>(() => PersonalSyncValidation.ValidateEntry(receipt.Binding, new("malformed", null, null)));
    }

    /// <summary>Output streaming stops at its byte bound and invalid Unicode cannot acquire an original-snapshot digest.</summary>
    [Fact]
    public void MessageAndOriginalUnicodeBoundsAreEnforced()
    {
        Assert.Throws<InvalidDataException>(() => PersonalSyncWire.Serialize(new string('x', PersonalSyncWire.MaximumMessageBytes)));
        Assert.Throws<InvalidDataException>(() => PersonalSyncWire.Deserialize<PersonalBinding>(new byte[PersonalSyncWire.MaximumMessageBytes + 1]));
        Assert.Throws<EncoderFallbackException>(() => PersonalSyncWire.SnapshotSha256("\uD800"));
    }

    private static PersonalBinding Binding() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
    private static string HashId() => Convert.ToHexStringLower(SHA256.HashData(Guid.NewGuid().ToByteArray()));
    private static PersonalOperation Operation()
    {
        Guid id = Guid.NewGuid();
        PersonalTask task = new(id, 1, 1, false, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "Synthetic", "", TaskPriority.None, null, PersonalTaskState.Open, null);
        return new(Guid.NewGuid(), Guid.NewGuid(), "writeRecord", PersonalItemKind.Task, id, HashId(), new(0, null),
            PersonalSnapshotCodec.Encode(task), null, "edit", null, null, "");
    }
}
