using System.Text.Json;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Storage;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Hierarchy;

/// <summary>Exercises actual durable item categories and safe container lifecycle behavior.</summary>
public sealed class ItemHierarchyTests
{
    /// <summary>Every supported explicit category survives restart without changing its identity or body.</summary>
    [Theory]
    [InlineData("note")]
    [InlineData("page")]
    [InlineData("procedure")]
    [InlineData("diagram")]
    [InlineData("folder")]
    public async Task CategoriesSurviveRestart(string kind)
    {
        using Files files = new();
        PageDto saved;
        using (SqliteLocalWorkspaceStore store = new(files.Path))
        {
            SpaceDto space = await store.SaveSpaceAsync(Guid.NewGuid(), "Synthetic space");
            saved = await store.CreateItemAsync(Guid.NewGuid(), space.Id, null, "Synthetic item", kind, PageItemKinds.EmptyFolderContentJson);
            Assert.Equal(kind, saved.ItemKind);
        }
        using SqliteLocalWorkspaceStore reopened = new(files.Path);
        Assert.Equal(saved, await reopened.GetPageAsync(saved.Id));
        Assert.Equal(kind != PageItemKinds.Note, await reopened.HasStructuredItemsAsync());
    }

    /// <summary>Folders accept nested containers and notes while refusing body or study-metadata editing.</summary>
    [Fact]
    public async Task FolderIsAContainerAndCannotBecomeAnEditablePage()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        SpaceDto space = await store.SaveSpaceAsync(Guid.NewGuid(), "Synthetic space");
        PageDto folder = await store.CreateItemAsync(Guid.NewGuid(), space.Id, null, "Folder", PageItemKinds.Folder, PageItemKinds.EmptyFolderContentJson);
        PageDto nested = await store.CreateItemAsync(Guid.NewGuid(), space.Id, folder.Id, "Nested", PageItemKinds.Folder, PageItemKinds.EmptyFolderContentJson);
        PageDto note = await store.CreateItemAsync(Guid.NewGuid(), space.Id, nested.Id, "Note", PageItemKinds.Note, "{}");
        await Assert.ThrowsAsync<ArgumentException>(() => store.SavePageAsync(folder.Id, space.Id, null, "Folder", "{\"text\":\"Changed\"}"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SavePageStudyDataAsync(folder.Id, new()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.CreateItemAsync(folder.Id, space.Id, null, "Converted", PageItemKinds.Note, "{}"));
        Assert.Equal(folder, await store.GetPageAsync(folder.Id));
        Assert.Equal(nested.Id, (await store.GetPageAsync(note.Id))!.ParentId);
    }

    /// <summary>Removing a folder with active descendants cannot strand its live documents.</summary>
    [Fact]
    public async Task FolderTrashRequiresItsContentsToBeTrashedFirst()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        SpaceDto space = await store.SaveSpaceAsync(Guid.NewGuid(), "Synthetic space");
        PageDto folder = await store.CreateItemAsync(Guid.NewGuid(), space.Id, null, "Folder", PageItemKinds.Folder, PageItemKinds.EmptyFolderContentJson);
        PageDto child = await store.CreateItemAsync(Guid.NewGuid(), space.Id, folder.Id, "Child", PageItemKinds.Page, "{}");
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SetPageTrashAsync(folder.Id, true));
        await store.SetPageTrashAsync(child.Id, true);
        await store.SetPageTrashAsync(folder.Id, true);
        await Assert.ThrowsAsync<ArgumentException>(() => store.SetPageTrashAsync(child.Id, false));
        await store.SetPageTrashAsync(folder.Id, false);
        Assert.False((await store.SetPageTrashAsync(child.Id, false)).IsTrashed);
    }

    /// <summary>Historical page-parent relations remain editable, but new or moved children require real folders.</summary>
    [Fact]
    public async Task LegacyPageParentIsPreservedOnlyWhenRelationshipIsUnchanged()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        SpaceDto space = await store.SaveSpaceAsync(Guid.NewGuid(), "Synthetic space");
        PageDto parent = await store.SavePageAsync(Guid.NewGuid(), space.Id, null, "Legacy parent", "{}");
        PageDto child = await store.SavePageAsync(Guid.NewGuid(), space.Id, null, "Legacy child", "{}");
        await files.MutateAsync("UPDATE entities SET payload=json_set(payload,'$.parentId',$value) WHERE id=$id;", child.Id, parent.Id.ToString("D"));
        PageDto changed = await store.SavePageAsync(child.Id, space.Id, parent.Id, "Retitled child", "{}");
        Assert.Equal(parent.Id, changed.ParentId);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateItemAsync(Guid.NewGuid(), space.Id, parent.Id, "New child", PageItemKinds.Note, "{}"));
        PageDto root = await store.SavePageAsync(Guid.NewGuid(), space.Id, null, "Root", "{}");
        await Assert.ThrowsAsync<ArgumentException>(() => store.SavePageAsync(root.Id, space.Id, parent.Id, "Moved", "{}"));
    }

    /// <summary>A future category is retained rather than downgraded by any ordinary local edit.</summary>
    [Fact]
    public async Task FutureCategoryBlocksMutationsWithoutChangingStoredData()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        SpaceDto space = await store.SaveSpaceAsync(Guid.NewGuid(), "Synthetic space");
        PageDto page = await store.SavePageAsync(Guid.NewGuid(), space.Id, null, "Future", "{}");
        await files.MutateAsync("UPDATE entities SET payload=json_set(payload,'$.itemKind',$value) WHERE id=$id;", page.Id, "future_kind");
        PageDto before = (await store.GetPageAsync(page.Id))!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SavePageAsync(page.Id, space.Id, null, "Changed", "{}"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SavePageStudyDataAsync(page.Id, new()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SetPageTrashAsync(page.Id, true));
        Assert.Equal(before, await store.GetPageAsync(page.Id));
        Assert.True(await store.HasStructuredItemsAsync());
    }

    /// <summary>A downgraded authoritative snapshot cannot acknowledge and erase a pending folder intent.</summary>
    [Fact]
    public async Task KindLossInSnapshotPreservesTheUnacknowledgedIntent()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        SpaceDto space = await store.SaveSpaceAsync(Guid.NewGuid(), "Synthetic space");
        PageDto folder = await store.CreateItemAsync(Guid.NewGuid(), space.Id, null, "Folder", PageItemKinds.Folder, PageItemKinds.EmptyFolderContentJson);
        IReadOnlyList<SyncOperationDto> pending = await store.GetPendingOperationsAsync();
        SyncOperationDto operation = pending.Single(value => value.EntityId == folder.Id);
        Guid server = Guid.NewGuid(), generation = Guid.NewGuid();
        SyncPushResponse receipts = new(generation, 1, [new(operation.OperationId, "accepted", 1, null, JsonSerializer.SerializeToElement(folder))]);
        SyncSnapshotResponse snapshot = new(server, generation, 1, [space], [folder with { ItemKind = PageItemKinds.Note }]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplySyncAsync(snapshot, receipts));
        Assert.Equal(folder, await store.GetPageAsync(folder.Id));
        Assert.Equal(pending.Select(value => value.OperationId), (await store.GetPendingOperationsAsync()).Select(value => value.OperationId));
    }

    /// <summary>An empty archive compatibility check neither creates storage nor needs a server.</summary>
    [Fact]
    public async Task CompatibilityProbeDoesNotCreateAnArchive()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        Assert.False(await store.HasStructuredItemsAsync());
        Assert.Empty(Directory.EnumerateFileSystemEntries(files.Path));
    }

    /// <summary>A clean snapshot cannot silently convert an existing folder when the outgoing queue is empty.</summary>
    [Fact]
    public async Task CleanSnapshotCannotConvertAFolderIntoANote()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        SpaceDto space = await store.SaveSpaceAsync(Guid.NewGuid(), "Synthetic space");
        PageDto folder = await store.CreateItemAsync(Guid.NewGuid(), space.Id, null, "Folder", PageItemKinds.Folder, PageItemKinds.EmptyFolderContentJson);
        SyncSnapshotResponse baseline = await AcknowledgeAsync(store, space, folder);
        Assert.Empty(await store.GetPendingOperationsAsync());
        SyncSnapshotResponse changed = baseline with { Cursor = baseline.Cursor + 1, Pages = [folder with { ItemKind = PageItemKinds.Note, Version = 2 }] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplySyncAsync(changed, new(changed.Generation, changed.Cursor, [])));
        Assert.Equal(PageItemKinds.Folder, (await store.GetPageAsync(folder.Id))!.ItemKind);
        Assert.Empty(await store.GetPendingOperationsAsync());
        Assert.Empty(await store.GetSyncIssuesAsync());
    }

    /// <summary>Choosing the server cannot import an incompatible type from a shadow written by an earlier client.</summary>
    [Fact]
    public async Task ServerConflictChoiceCannotConvertAnImmutableCategory()
    {
        using Files files = new();
        using SqliteLocalWorkspaceStore store = new(files.Path);
        SpaceDto space = await store.SaveSpaceAsync(Guid.NewGuid(), "Synthetic space");
        PageDto folder = await store.CreateItemAsync(Guid.NewGuid(), space.Id, null, "Folder", PageItemKinds.Folder, PageItemKinds.EmptyFolderContentJson);
        SyncSnapshotResponse baseline = await AcknowledgeAsync(store, space, folder);
        PageDto draft = await store.SavePageAsync(folder.Id, space.Id, null, "Local rename", PageItemKinds.EmptyFolderContentJson);
        SyncOperationDto pending = Assert.Single(await store.GetPendingOperationsAsync());
        PageDto remote = folder with { Title = "Remote rename", Version = 2 };
        SyncSnapshotResponse conflict = baseline with { Cursor = baseline.Cursor + 1, Pages = [remote] };
        await store.ApplySyncAsync(conflict, new(conflict.Generation, conflict.Cursor,
            [new(pending.OperationId, "conflict", remote.Version, "Synthetic conflict", JsonSerializer.SerializeToElement(remote, JsonSerializerOptions.Web))]));
        await files.MutateAsync("UPDATE server_shadow SET payload=json_set(payload,'$.itemKind',$value) WHERE entity_id=$id;", folder.Id, PageItemKinds.Note);
        LocalSyncIssue issue = Assert.Single(await store.GetSyncIssuesAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ResolveSyncIssueAsync(folder.Id, false));
        Assert.Equal(draft, await store.GetPageAsync(folder.Id));
        Assert.Equal(issue, Assert.Single(await store.GetSyncIssuesAsync()));
    }

    /// <summary>Models a coherent acknowledgment without network access or production archive files.</summary>
    private static async Task<SyncSnapshotResponse> AcknowledgeAsync(SqliteLocalWorkspaceStore store, SpaceDto space, PageDto page)
    {
        IReadOnlyList<SyncOperationDto> operations = await store.GetPendingOperationsAsync();
        SyncSnapshotResponse snapshot = new(Guid.NewGuid(), Guid.NewGuid(), 1, [space], [page]);
        OperationReceiptDto[] receipts = operations.Select(operation => new OperationReceiptDto(operation.OperationId,
            "accepted", 1, null, operation.Payload.Clone())).ToArray();
        await store.ApplySyncAsync(snapshot, new(snapshot.Generation, snapshot.Cursor, receipts));
        return snapshot;
    }

    /// <summary>Owns a uniquely named synthetic archive and removes it only after validating its scope.</summary>
    private sealed class Files : IDisposable
    {
        /// <summary>Creates a disposable archive directly beneath the system temporary directory.</summary>
        internal Files()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "StudyDesk.Item.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }
        /// <summary>Gets the private synthetic archive location.</summary>
        internal string Path { get; }
        /// <summary>Models a preexisting archive format without touching any production path.</summary>
        internal async Task MutateAsync(string sql, Guid id, string value)
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = System.IO.Path.Combine(Path, "workspace.sqlite3"), Pooling = false }.ToString());
            await connection.OpenAsync();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$value", value);
            await command.ExecuteNonQueryAsync();
        }
        /// <summary>Checks the resolved absolute parent and generated prefix before removing test files.</summary>
        public void Dispose()
        {
            string full = System.IO.Path.GetFullPath(Path);
            if (System.IO.Path.GetDirectoryName(full) != System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetTempPath())
                || !System.IO.Path.GetFileName(full).StartsWith("StudyDesk.Item.Tests-", StringComparison.Ordinal))
            { throw new InvalidOperationException("The fixture directory escaped its scope."); }
            Directory.Delete(full, true);
        }
    }
}
