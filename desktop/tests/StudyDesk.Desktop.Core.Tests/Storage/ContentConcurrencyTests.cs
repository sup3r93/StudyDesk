using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Storage;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Storage;

/// <summary>Exercises conditional editor saves against independent writers sharing a real temporary SQLite archive.</summary>
public sealed class ContentConcurrencyTests
{
    /// <summary>A second writer's text, title, parent or trash change cannot be overwritten by an unseen draft.</summary>
    [Theory]
    [InlineData("body")]
    [InlineData("title")]
    [InlineData("parent")]
    [InlineData("trash")]
    public async Task StaleDraftPreservesOtherWriterAndAllDurableQueues(string change)
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore first = new(files.Path);
        using SqliteLocalWorkspaceStore second = new(files.Path);
        PageDto baseline = await SeedAsync(first);
        PageDto folder = await first.CreateItemAsync(Guid.NewGuid(), baseline.SpaceId, null,
            "Synthetic folder", PageItemKinds.Folder, PageItemKinds.EmptyFolderContentJson);
        PageDto latest = change == "trash"
            ? await second.SetPageTrashAsync(baseline.Id, true)
            : await second.SavePageAsync(baseline.Id, baseline.SpaceId,
                change == "parent" ? folder.Id : null,
                change == "title" ? "Unseen title" : baseline.Title,
                change == "body" ? "{\"text\":\"Unseen body\"}" : baseline.ContentJson);
        // Freeze actual operations before the rejected save to cover immutable in-flight work as well.
        var pending = await first.GetPendingOperationsAsync();
        string[] identities = pending.Select(operation => operation.OperationId.ToString("D")).ToArray();
        long revisions = await files.RevisionCountAsync();

        LocalPageContentConflictException error = await Assert.ThrowsAsync<LocalPageContentConflictException>(
            () => first.SavePageContentAsync(baseline, "Local stale title", "{\"text\":\"Local draft\"}"));

        Assert.Equal(baseline.Id, error.PageId);
        Assert.DoesNotContain("Unseen", error.Message, StringComparison.Ordinal);
        Assert.Equal(latest, await first.GetPageAsync(baseline.Id));
        Assert.Equal(revisions, await files.RevisionCountAsync());
        Assert.Equal(identities, (await first.GetPendingOperationsAsync()).Select(operation => operation.OperationId.ToString("D")));
    }

    /// <summary>Independent metadata-only changes do not cause false text conflicts or erase the latest metadata.</summary>
    [Fact]
    public async Task MetadataOnlyChangeIsMergedWithoutUsingItsVersionAsTextBaseline()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore first = new(files.Path);
        using SqliteLocalWorkspaceStore second = new(files.Path);
        PageDto baseline = await SeedAsync(first);
        PageDto metadata = await second.SavePageStudyDataAsync(baseline.Id,
            new PageStudyDataDto { Progress = new StudyProgressDto { Status = "in_progress", Percent = 47 } });

        PageDto result = await first.SavePageContentAsync(baseline, "Saved text", "{\"text\":\"Local body\"}");

        Assert.Equal(metadata.StudyDataJson, result.StudyDataJson);
        Assert.Equal(metadata.Version + 1, result.Version);
        Assert.Equal("Saved text", result.Title);
        Assert.Equal(result, await second.GetPageAsync(baseline.Id));
    }

    /// <summary>Refreshing metadata from a newer row cannot authorize overwriting a body the editor never loaded.</summary>
    [Fact]
    public async Task MetadataRefreshDoesNotInvalidateTheOriginalTextBaseline()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore first = new(files.Path);
        using SqliteLocalWorkspaceStore second = new(files.Path);
        PageDto loaded = await SeedAsync(first);
        await second.SavePageAsync(loaded.Id, loaded.SpaceId, null, "External", "{\"text\":\"External\"}");
        PageDto metadataRefresh = await first.SavePageStudyDataAsync(loaded.Id, new PageStudyDataDto
        {
            Progress = new StudyProgressDto { Status = "in_progress", Percent = 65 },
        }, loaded.StudyDataJson);
        long revisions = await files.RevisionCountAsync();

        await Assert.ThrowsAsync<LocalPageContentConflictException>(
            () => first.SavePageContentAsync(loaded, "Local", loaded.ContentJson));

        Assert.Equal(metadataRefresh, await first.GetPageAsync(loaded.Id));
        Assert.Equal(revisions, await files.RevisionCountAsync());
    }

    /// <summary>Even a stale proposed value identical to the current row must not acknowledge an unseen baseline.</summary>
    [Fact]
    public async Task BaselineCheckPrecedesNoOpDetection()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        PageDto loaded = await SeedAsync(store);
        PageDto changed = await store.SavePageAsync(loaded.Id, loaded.SpaceId, null, "Changed", "{}");
        await Assert.ThrowsAsync<LocalPageContentConflictException>(
            () => store.SavePageContentAsync(loaded, changed.Title, changed.ContentJson));
        Assert.Equal(changed, await store.GetPageAsync(loaded.Id));
    }

    /// <summary>A matching no-op returns the latest metadata without creating another local revision or operation.</summary>
    [Fact]
    public async Task MatchingNoOpPreservesMetadataAndRevisionCount()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        PageDto loaded = await SeedAsync(store);
        PageDto metadata = await store.SavePageStudyDataAsync(loaded.Id, new PageStudyDataDto
        {
            Progress = new StudyProgressDto { Status = "in_progress", Percent = 12 },
        });
        long revisions = await files.RevisionCountAsync();
        var pending = await store.GetPendingOperationsAsync();
        PageDto result = await store.SavePageContentAsync(loaded, loaded.Title, loaded.ContentJson);
        Assert.Equal(metadata, result);
        Assert.Equal(revisions, await files.RevisionCountAsync());
        Assert.Equal(pending.Select(operation => operation.OperationId),
            (await store.GetPendingOperationsAsync()).Select(operation => operation.OperationId));
    }

    /// <summary>Two independent store instances conditionally writing one baseline cannot both succeed.</summary>
    [Fact]
    public async Task ExactlyOneCompetingConditionalWriterCommits()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore first = new(files.Path);
        using SqliteLocalWorkspaceStore second = new(files.Path);
        PageDto loaded = await SeedAsync(first);
        async Task<bool> AttemptAsync(SqliteLocalWorkspaceStore store, string title)
        {
            try
            {
                await store.SavePageContentAsync(loaded, title, "{}");
                return true;
            }
            catch (LocalPageContentConflictException) { return false; }
        }
        bool[] results = await Task.WhenAll(Task.Run(() => AttemptAsync(first, "First writer")),
            Task.Run(() => AttemptAsync(second, "Second writer")));
        Assert.Single(results, result => result);
        Assert.Equal(3, await files.RevisionCountAsync());
    }

    /// <summary>A missing page is a conflict, never an implicit recreation of a deleted identity.</summary>
    [Fact]
    public async Task MissingBaselineCannotCreateAnEntity()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        PageDto loaded = await SeedAsync(store);
        PageDto missing = loaded with { Id = Guid.NewGuid() };
        await Assert.ThrowsAsync<LocalPageContentConflictException>(
            () => store.SavePageContentAsync(missing, "Missing", "{}"));
        Assert.Null(await store.GetPageAsync(missing.Id));
        Assert.Equal(2, await files.RevisionCountAsync());
    }

    /// <summary>Metadata from a future schema remains byte-for-byte opaque during an independent supported text edit.</summary>
    [Fact]
    public async Task TextSavePreservesOpaqueFutureMetadata()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        PageDto loaded = await SeedAsync(store);
        const string future = "{\"schemaVersion\":97,\"future\":{\"private\":true}}";
        await files.SetMetadataAsync(loaded.Id, future);
        PageDto saved = await store.SavePageContentAsync(loaded, "Revised", "{}");
        Assert.Equal(future, saved.StudyDataJson);
        Assert.Equal(saved, await store.GetPageAsync(saved.Id));
    }

    /// <summary>Uses only synthetic data and ordinary supported page creation.</summary>
    private static async Task<PageDto> SeedAsync(SqliteLocalWorkspaceStore store)
    {
        SpaceDto space = await store.SaveSpaceAsync(Guid.NewGuid(), "Synthetic space");
        return await store.CreateItemAsync(Guid.NewGuid(), space.Id, null, "Loaded title",
            PageItemKinds.Note, "{\"text\":\"Loaded body\"}");
    }

    /// <summary>Owns one synthetic temporary archive and checks the absolute cleanup scope.</summary>
    private sealed class Files : IDisposable
    {
        private readonly string owned = System.IO.Path.GetFullPath(System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "StudyDesk-content-cas-" + Guid.NewGuid().ToString("N")));
        internal string Path => owned;
        private SqliteConnection Open()
        {
            SqliteConnection connection = new(new SqliteConnectionStringBuilder
            {
                DataSource = System.IO.Path.Combine(owned, "workspace.sqlite3"),
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            }.ToString());
            connection.Open();
            return connection;
        }
        internal async Task<long> RevisionCountAsync()
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM local_revisions;";
            return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        }
        internal async Task SetMetadataAsync(Guid id, string json)
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE entities SET payload=json_set(payload,'$.studyDataJson',$value) WHERE id=$id;";
            command.Parameters.AddWithValue("$value", json);
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            await command.ExecuteNonQueryAsync();
        }
        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            string parent = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath());
            if (!owned.StartsWith(parent, StringComparison.OrdinalIgnoreCase)
                || !System.IO.Path.GetFileName(owned).StartsWith("StudyDesk-content-cas-", StringComparison.Ordinal))
            { throw new InvalidOperationException("The synthetic test cleanup path escaped its owned scope."); }
            if (Directory.Exists(owned)) { Directory.Delete(owned, recursive: true); }
        }
    }
}
