using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace StudyDesk.Backup.Tests;

/// <summary>Exercises the real offline engine only with private synthetic temporary SQLite files.</summary>
public sealed partial class BackupEngineTests
{
    /// <summary>Verifies the exact databases, immutable in-flight work, revisions and recovery bytes survive an inert roundtrip.</summary>
    [Fact]
    public async Task RoundtripPreservesDatabasesInflightRevisionsAndRecoveryWithoutActivation()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string workspace = Path.Combine(fixture.Source, "workspace.sqlite3");
        string personal = Path.Combine(fixture.Source, "personal-study.sqlite3");
        IReadOnlyList<string> workspaceRows = BackupFixture.Rows(workspace);
        IReadOnlyList<string> personalRows = BackupFixture.Rows(personal);
        byte[] recovery = File.ReadAllBytes(Path.Combine(fixture.Source, fixture.RecoveryRelative));
        BackupPlan plan = BackupPlan.Create(fixture.Source, fixture.Archive);
        Assert.Equal(BackupCompleteness.PersistedDataOnly, plan.Completeness);
        BackupResult result = await plan.ApplyAsync();
        Assert.True(result.Published);
        Assert.False(result.Uncertain);
        VerifiedBackupArchive verified = BackupArchive.Verify(fixture.Archive);
        Assert.Equal(result.BackupId, verified.BackupId);
        Assert.Equal(new BackupSourceSync(fixture.Server, fixture.Generation, 5, null), verified.SourceSync);
        Assert.All(verified.DatabaseCaptures, capture => Assert.True(capture.Present));
        Assert.DoesNotContain(verified.Files, file => file.Path.Contains("token", StringComparison.OrdinalIgnoreCase) || file.Path.Contains("cache", StringComparison.OrdinalIgnoreCase)
            || file.Path.Contains("connection", StringComparison.OrdinalIgnoreCase) || file.Path.Contains(".env", StringComparison.Ordinal));
        RecoveryExtractionResult extracted = await RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction).ApplyAsync();
        Assert.True(extracted.Published);
        Assert.False(extracted.Uncertain);
        Assert.False(extracted.ActivationAvailable);
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "workspace.sqlite3")));
        Assert.False(File.Exists(Path.Combine(fixture.Extraction, "personal-study.sqlite3")));
        Assert.Equal(workspaceRows, BackupFixture.Rows(Path.Combine(fixture.Extraction, "snapshots", "workspace.snapshot.sqlite3")));
        Assert.Equal(personalRows, BackupFixture.Rows(Path.Combine(fixture.Extraction, "snapshots", "personal.snapshot.sqlite3")));
        Assert.Equal(recovery, File.ReadAllBytes(Path.Combine(fixture.Extraction, fixture.RecoveryRelative)));
        Assert.Equal(workspaceRows, BackupFixture.Rows(workspace));
        Assert.Equal(personalRows, BackupFixture.Rows(personal));
        Assert.Contains(workspaceRows, row => row.StartsWith("sent_operations:", StringComparison.Ordinal));
        Assert.Contains(workspaceRows, row => row.StartsWith("outbox:", StringComparison.Ordinal));
        Assert.Contains(workspaceRows, row => row.StartsWith("local_revisions:", StringComparison.Ordinal));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies an unused personal store is explicitly absent and is never silently created.</summary>
    [Fact]
    public async Task MissingPersonalDatabaseIsRecordedWithoutSourceCreation()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync(personal: false);
        BackupResult result = await BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync();
        Assert.True(result.Published);
        Assert.False(result.Uncertain);
        VerifiedBackupArchive verified = BackupArchive.Verify(fixture.Archive);
        Assert.False(verified.DatabaseCaptures.Single(capture => capture.Name == "personal").Present);
        Assert.DoesNotContain(verified.Files, file => file.Path == BackupLimits.Personal);
        Assert.False(File.Exists(Path.Combine(fixture.Source, "personal-study.sqlite3")));
    }

    /// <summary>Verifies caller-captured draft bytes remain distinct from the default persisted-data-only coverage.</summary>
    [Fact]
    public async Task CapturedDraftEnvelopeIsImmutableAndIncludedExactly()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        const string json = "{\"formatVersion\":1,\"drafts\":[{\"title\":\"\",\"rawDate\":\"2026-02-30\",\"content\":\"Unconfirmed synthetic draft\"}]}";
        BackupDraftCapture drafts = BackupDraftCapture.FromJson(json);
        BackupResult result = await BackupPlan.Create(fixture.Source, fixture.Archive, drafts).ApplyAsync();
        Assert.Equal(BackupCompleteness.CapturedDraftsIncluded, result.Completeness);
        await RecoveryExtractionPlan.Create(fixture.Archive, fixture.Extraction).ApplyAsync();
        Assert.Equal(json, File.ReadAllText(Path.Combine(fixture.Extraction, BackupLimits.DraftName)));
    }

    /// <summary>Verifies a changed exact recovery inventory invalidates preview instead of skipping user work.</summary>
    [Fact]
    public async Task ChangedRecoveryAfterPreviewFailsWithoutPublishing()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        BackupPlan plan = BackupPlan.Create(fixture.Source, fixture.Archive);
        File.AppendAllText(Path.Combine(fixture.Source, fixture.RecoveryRelative), " ");
        BackupException error = await Assert.ThrowsAsync<BackupException>(() => plan.ApplyAsync());
        Assert.Equal("plan_stale", error.Code);
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }

    /// <summary>Verifies future schema identity is refused on the copy and the original database is not downgraded.</summary>
    [Fact]
    public async Task FuturePersonalSchemaFailsWithoutChangingSourceBytes()
    {
        using var fixture = new BackupFixture();
        await fixture.SeedAsync();
        string path = Path.Combine(fixture.Source, "personal-study.sqlite3");
        BackupFixture.Execute(path, "PRAGMA user_version=2;");
        byte[] before = File.ReadAllBytes(path);
        await Assert.ThrowsAsync<BackupException>(() => BackupPlan.Create(fixture.Source, fixture.Archive).ApplyAsync());
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(File.Exists(fixture.Archive));
        fixture.AssertSentinel();
    }
}
