using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace StudyDesk.Backup.Tests;

/// <summary>Preserves versioned editor recovery as opaque inert bytes and refuses unsupported envelopes.</summary>
public sealed partial class BackupEngineTests
{
    private const string EditorRecoveryJson = """
        {
          "format": "studydesk-editor-draft-recovery",
          "formatVersion": 1,
          "capturedAtUtc": "2026-11-29T01:02:03.0000000+00:00",
          "draft": {
            "pageId": "895f4742-a214-48f1-95b7-1d3feb841984",
            "baseline": {
              "version": 3,
              "spaceId": "3534b72c-25f8-47d1-9080-099a7ccba6a2",
              "parentId": null,
              "title": "Synthetic original",
              "contentJson": "{\"type\":\"doc\",\"content\":[]}",
              "itemKind": "page",
              "isTrashed": false
            },
            "rawTitle": "  Synthetic unsaved title  ",
            "contentJson": "{\"type\":\"doc\",\"futureOpaquePayload\":{\"text\":\"àèìòù\"}}",
            "studyDataJson": null,
            "studyBaseJson": "{}",
            "rawNextReviewText": "31/02/2026",
            "culture": "it-IT",
            "revision": 8,
            "savedRevision": 6,
            "studyRevision": 4,
            "savedStudyRevision": 2
          }
        }
        """;

    /// <summary>Verifies the current editor envelope and existing conflict recovery survive archive and inert extraction byte-for-byte.</summary>
    [Fact]
    public async Task EditorRecoveryIsPreservedExactlyBesideConflictRecoveryWithoutActivation()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string relative = "recovery/" + Guid.NewGuid().ToString("N") + "-" + Guid.NewGuid().ToString("N") + ".json";
        byte[] editor = Encoding.UTF8.GetBytes(EditorRecoveryJson);
        byte[] conflict = File.ReadAllBytes(Path.Combine(fixture.Source, fixture.RecoveryRelative));
        File.WriteAllBytes(Path.Combine(fixture.Source, relative), editor);
        BackupResult backup = await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        Assert.True(backup.Published);
        Assert.False(backup.Uncertain);
        Assert.Equal(BackupCompleteness.PersistedDataOnly, backup.Completeness);
        using (ZipArchive archive = ZipFile.OpenRead(fixture.Archive))
        {
            using Stream input = archive.GetEntry(relative)!.Open();
            using MemoryStream bytes = new();
            await input.CopyToAsync(bytes);
            Assert.Equal(editor, bytes.ToArray());
        }
        VerifiedBackupArchive verified = BackupArchive.Verify(fixture.Archive);
        Assert.Contains(verified.Files, file => file.Path == relative && file.Length == editor.LongLength);
        RecoveryExtractionResult extraction = await RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction).ApplyAsync();
        Assert.True(extraction.Published);
        Assert.False(extraction.Uncertain);
        Assert.False(extraction.ActivationAvailable);
        Assert.Equal(editor, File.ReadAllBytes(Path.Combine(fixture.Extraction, relative)));
        Assert.Equal(conflict, File.ReadAllBytes(Path.Combine(fixture.Extraction, fixture.RecoveryRelative)));
        Assert.Equal(editor, File.ReadAllBytes(Path.Combine(fixture.Source, relative)));
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "workspace.sqlite3")));
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "connection.json")));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies root schema, version and UTC capture validation without interpreting the opaque editor draft.</summary>
    [Theory]
    [InlineData("version")]
    [InlineData("duplicate")]
    [InlineData("unexpected")]
    [InlineData("missing")]
    [InlineData("non-utc")]
    [InlineData("noncanonical")]
    [InlineData("null-draft")]
    [InlineData("array-draft")]
    [InlineData("unknown-format")]
    [InlineData("nonstring-format")]
    public void UnsupportedEditorRecoveryEnvelopeIsRejected(string mutation)
    {
        byte[] bytes = EditorRecoveryMutation(mutation);
        BackupException error = Assert.Throws<BackupException>(() => BackupFormat.ValidateRecovery(bytes));
        Assert.Equal("backup_invalid", error.Code);
    }

    /// <summary>Verifies a valid JSON editor envelope above four MiB is refused without truncating the source.</summary>
    [Fact]
    public async Task OversizedEditorRecoveryFailsWithoutTruncationOrPublication()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        JsonNode envelope = JsonNode.Parse(EditorRecoveryJson)!;
        envelope["draft"]!["rawTitle"] = new string('x', BackupLimits.Recovery);
        byte[] bytes = Encoding.UTF8.GetBytes(envelope.ToJsonString());
        Assert.True(bytes.Length > BackupLimits.Recovery);
        string path = Path.Combine(fixture.Source, fixture.RecoveryRelative);
        File.WriteAllBytes(path, bytes);
        BackupException error = Assert.Throws<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive));
        Assert.Equal("limit_exceeded", error.Code);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies recomputed public checksums do not authorize future or duplicate editor envelopes for extraction.</summary>
    [Theory]
    [InlineData("version")]
    [InlineData("duplicate")]
    public async Task UnsupportedEditorRecoveryInChecksummedArchiveCannotBeExtracted(string mutation)
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        RewriteArchive(fixture.Archive, files =>
        {
            byte[] invalid = EditorRecoveryMutation(mutation);
            files[fixture.RecoveryRelative] = invalid;
            JsonNode manifest = JsonNode.Parse(files[BackupLimits.ManifestName])!;
            foreach (JsonNode? entry in manifest["files"]!.AsArray())
            {
                if (entry!["path"]!.GetValue<string>() != fixture.RecoveryRelative) { continue; }
                entry["length"] = invalid.LongLength;
                entry["sha256"] = Convert.ToHexString(SHA256.HashData(invalid));
            }
            files[BackupLimits.ManifestName] = Encoding.UTF8.GetBytes(manifest.ToJsonString());
        });
        BackupException error = Assert.Throws<BackupException>(() => RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction));
        Assert.Equal("backup_invalid", error.Code);
        Assert.False(Directory.Exists(fixture.Extraction));
        Assert.Empty(Directory.EnumerateDirectories(fixture.Output, ".studydesk-backup-*"));
        fixture.AssertSentinel();
    }

    private static byte[] EditorRecoveryMutation(string mutation)
    {
        string json = mutation switch
        {
            "version" => EditorRecoveryJson.Replace("\"formatVersion\": 1,", "\"formatVersion\": 2,", StringComparison.Ordinal),
            "duplicate" => EditorRecoveryJson.Replace("\"formatVersion\": 1,", "\"formatVersion\": 1,\"formatVersion\": 1,", StringComparison.Ordinal),
            "unexpected" => EditorRecoveryJson.Replace("\"draft\": {", "\"unexpected\": true,\"draft\": {", StringComparison.Ordinal),
            "missing" => EditorRecoveryJson.Replace("\"capturedAtUtc\": \"2026-11-29T01:02:03.0000000+00:00\",", "", StringComparison.Ordinal),
            "non-utc" => EditorRecoveryJson.Replace(".0000000+00:00", ".0000000+01:00", StringComparison.Ordinal),
            "noncanonical" => EditorRecoveryJson.Replace("2026-11-29T01:02:03.0000000+00:00", "2026-11-29T01:02:03+00:00", StringComparison.Ordinal),
            "null-draft" => "{\"format\":\"studydesk-editor-draft-recovery\",\"formatVersion\":1,\"capturedAtUtc\":\"2026-11-29T01:02:03.0000000+00:00\",\"draft\":null}",
            "array-draft" => "{\"format\":\"studydesk-editor-draft-recovery\",\"formatVersion\":1,\"capturedAtUtc\":\"2026-11-29T01:02:03.0000000+00:00\",\"draft\":[]}",
            "unknown-format" => EditorRecoveryJson.Replace("studydesk-editor-draft-recovery", "studydesk-editor-draft-recovery-future", StringComparison.Ordinal),
            "nonstring-format" => EditorRecoveryJson.Replace("\"studydesk-editor-draft-recovery\"", "1", StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
        };
        return Encoding.UTF8.GetBytes(json);
    }
}
