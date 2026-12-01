using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Server.Core.Storage;
using Xunit;

namespace StudyDesk.Server.Tests.Hierarchy;

/// <summary>Exercises authoritative item-category retention and container lifecycle using the actual SQLite protocol.</summary>
public sealed class ServerItemKindTests
{
    /// <summary>Legacy updates retain folder identity; a legacy body write cannot make that folder editable.</summary>
    [Fact]
    public async Task LegacyPayloadRetainsFolderAndCannotSupplyDocumentContent()
    {
        using Fixture fixture = new();
        PageDto folder = await fixture.CreateAsync(PageItemKinds.Folder);
        JsonObject legacy = JsonSerializer.SerializeToNode(folder, JsonSerializerOptions.Web)!.AsObject();
        legacy.Remove("itemKind");
        legacy["title"] = "Renamed folder";
        Assert.Equal("accepted", (await fixture.PushAsync(folder.Id, folder.Version, legacy)).Status);
        PageDto saved = (await fixture.Store.GetSnapshotAsync()).Pages.Single();
        Assert.Equal(PageItemKinds.Folder, saved.ItemKind);
        legacy["contentJson"] = "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\"}]}";
        Assert.Equal("invalid", (await fixture.PushAsync(saved.Id, saved.Version, legacy)).Status);
        Assert.Equal(saved, (await fixture.Store.GetSnapshotAsync()).Pages.Single());
    }

    /// <summary>Malformed, null, future and differently cased categories cannot mutate an existing item.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("4")]
    [InlineData("\"future\"")]
    [InlineData("\"Folder\"")]
    [InlineData("\"\"")]
    public async Task InvalidKindsDoNotChangeTheAuthoritativeRow(string raw)
    {
        using Fixture fixture = new();
        PageDto page = await fixture.CreateAsync(PageItemKinds.Note);
        JsonObject payload = JsonSerializer.SerializeToNode(page, JsonSerializerOptions.Web)!.AsObject();
        payload["itemKind"] = JsonNode.Parse(raw);
        Assert.Equal("invalid", (await fixture.PushAsync(page.Id, page.Version, payload)).Status);
        Assert.Equal(page, (await fixture.Store.GetSnapshotAsync()).Pages.Single());
    }

    /// <summary>Case-insensitive duplicate aliases are rejected before DTO defaults can mask the submitted type.</summary>
    [Fact]
    public async Task DuplicateAliasesAndCategoryConversionsAreRejected()
    {
        using Fixture fixture = new();
        PageDto page = await fixture.CreateAsync(PageItemKinds.Note);
        // Parse without Web's case-insensitive JsonNode options so both raw aliases actually survive the fixture.
        JsonObject payload = JsonNode.Parse(JsonSerializer.Serialize(page, JsonSerializerOptions.Web))!.AsObject();
        payload["ItemKind"] = PageItemKinds.Note;
        Assert.Equal("invalid", (await fixture.PushAsync(page.Id, page.Version, payload)).Status);
        payload.Remove("ItemKind");
        payload["itemKind"] = PageItemKinds.Folder;
        Assert.Equal("invalid", (await fixture.PushAsync(page.Id, page.Version, payload)).Status);
        Assert.Equal(page, (await fixture.Store.GetSnapshotAsync()).Pages.Single());
    }

    /// <summary>Folders cannot be trashed while a live descendant remains, or accept editable study metadata.</summary>
    [Fact]
    public async Task FolderLifecyclePreservesChildrenAndRejectsStudyMetadata()
    {
        using Fixture fixture = new();
        PageDto folder = await fixture.CreateAsync(PageItemKinds.Folder);
        PageDto child = await fixture.CreateAsync(PageItemKinds.Page, folder.Id);
        JsonObject trash = JsonSerializer.SerializeToNode(folder with { IsTrashed = true }, JsonSerializerOptions.Web)!.AsObject();
        Assert.Equal("invalid", (await fixture.PushAsync(folder.Id, folder.Version, trash, "trashPage")).Status);
        JsonObject study = JsonSerializer.SerializeToNode(folder, JsonSerializerOptions.Web)!.AsObject();
        study["studyDataJson"] = StudyDataCodec.Serialize(new() { Progress = new() { Percent = 5, Status = "in_progress" } });
        Assert.Equal("invalid", (await fixture.PushAsync(folder.Id, folder.Version, study)).Status);
        Assert.Equal("accepted", (await fixture.PushAsync(child.Id, child.Version,
            JsonSerializer.SerializeToNode(child with { IsTrashed = true }, JsonSerializerOptions.Web)!, "trashPage")).Status);
        Assert.Equal("accepted", (await fixture.PushAsync(folder.Id, folder.Version, trash, "trashPage")).Status);
        PageDto currentChild = (await fixture.Store.GetSnapshotAsync()).Pages.Single(page => page.Id == child.Id);
        Assert.Equal("invalid", (await fixture.PushAsync(child.Id, currentChild.Version,
            JsonSerializer.SerializeToNode(currentChild with { IsTrashed = false }, JsonSerializerOptions.Web)!, "restorePage")).Status);
    }

    /// <summary>Historical page-parent links survive ordinary edits while new page parents are forbidden.</summary>
    [Fact]
    public async Task ExistingLegacyParentIsPreservedWithoutPermittingNewPageParents()
    {
        using Fixture fixture = new();
        PageDto parent = await fixture.CreateAsync(PageItemKinds.Note);
        PageDto child = await fixture.CreateAsync(PageItemKinds.Note);
        await fixture.SetLegacyParentAsync(child.Id, parent.Id);
        PageDto legacy = (await fixture.Store.GetSnapshotAsync()).Pages.Single(page => page.Id == child.Id);
        Assert.Equal("accepted", (await fixture.PushAsync(child.Id, legacy.Version,
            JsonSerializer.SerializeToNode(legacy with { Title = "Updated legacy child" }, JsonSerializerOptions.Web)!)).Status);
        PageDto proposed = new(Guid.NewGuid(), fixture.SpaceId, parent.Id, "New child", PageItemKinds.EmptyFolderContentJson, 0, false, DateTimeOffset.UtcNow);
        Assert.Equal("invalid", (await fixture.PushAsync(proposed.Id, 0, JsonSerializer.SerializeToNode(proposed, JsonSerializerOptions.Web)!)).Status);
    }

    /// <summary>Moving an ancestor below its own descendant cannot create a cycle of containers.</summary>
    [Fact]
    public async Task ContainerCyclesAreRejectedAtomically()
    {
        using Fixture fixture = new();
        PageDto parent = await fixture.CreateAsync(PageItemKinds.Folder);
        PageDto child = await fixture.CreateAsync(PageItemKinds.Folder, parent.Id);
        Assert.Equal("invalid", (await fixture.PushAsync(parent.Id, parent.Version,
            JsonSerializer.SerializeToNode(parent with { ParentId = child.Id }, JsonSerializerOptions.Web)!)).Status);
        Assert.Equal(parent, (await fixture.Store.GetSnapshotAsync()).Pages.Single(page => page.Id == parent.Id));
    }

    /// <summary>Owns one synthetic server archive, stable identity and initialized study space.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly string directory;
        private readonly Guid device = Guid.NewGuid();
        private Guid generation;
        /// <summary>Creates an archive only below a uniquely named system-temporary directory.</summary>
        internal Fixture()
        {
            directory = Path.Combine(Path.GetTempPath(), "StudyDesk.ServerItem.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            Store = new(directory);
            SpaceId = Guid.NewGuid();
        }
        /// <summary>Gets the real server persistence boundary.</summary>
        internal SqliteServerWorkspaceStore Store { get; }
        /// <summary>Gets the fixture-owned space identity.</summary>
        internal Guid SpaceId { get; }
        /// <summary>Initializes and creates a real categorized page through the retryable operation protocol.</summary>
        internal async Task<PageDto> CreateAsync(string kind, Guid? parent = null)
        {
            if (generation == Guid.Empty)
            {
                generation = (await Store.GetSnapshotAsync()).Generation;
                SyncOperationDto space = new(Guid.NewGuid(), "upsertSpace", SpaceId, 0,
                    JsonSerializer.SerializeToElement(new SpaceDto(SpaceId, "Synthetic space", 0, false, DateTimeOffset.UtcNow), JsonSerializerOptions.Web));
                Assert.Equal("accepted", Assert.Single((await Store.ApplyOperationsAsync(device, new(generation, [space]))).Receipts).Status);
            }
            PageDto page = new(Guid.NewGuid(), SpaceId, parent, "Synthetic " + kind, PageItemKinds.EmptyFolderContentJson, 0, false, DateTimeOffset.UtcNow) { ItemKind = kind };
            OperationReceiptDto receipt = await PushAsync(page.Id, 0, JsonSerializer.SerializeToNode(page, JsonSerializerOptions.Web)!);
            Assert.Equal("accepted", receipt.Status);
            return receipt.CurrentEntity!.Value.Deserialize<PageDto>(JsonSerializerOptions.Web)!;
        }
        /// <summary>Submits one caller-shaped raw JSON payload without hiding invalid category fields.</summary>
        internal async Task<OperationReceiptDto> PushAsync(Guid id, long version, JsonNode node, string kind = "upsertPage")
        {
            SyncOperationDto operation = new(Guid.NewGuid(), kind, id, version, JsonSerializer.SerializeToElement(node));
            return Assert.Single((await Store.ApplyOperationsAsync(device, new(generation, [operation]))).Receipts);
        }
        /// <summary>Models a pre-category stored hierarchy without changing any archive outside the fixture.</summary>
        internal async Task SetLegacyParentAsync(Guid child, Guid parent)
        {
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "workspace.sqlite3"), Pooling = false }.ToString());
            await connection.OpenAsync();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE pages SET parent_id=$parent WHERE id=$id;";
            command.Parameters.AddWithValue("$parent", parent.ToString("D"));
            command.Parameters.AddWithValue("$id", child.ToString("D"));
            await command.ExecuteNonQueryAsync();
        }
        /// <summary>Verifies the resolved parent and generated prefix before deleting only synthetic files.</summary>
        public void Dispose()
        {
            Store.Dispose();
            string full = Path.GetFullPath(directory);
            if (Path.GetDirectoryName(full) != Path.TrimEndingDirectorySeparator(Path.GetTempPath())
                || !Path.GetFileName(full).StartsWith("StudyDesk.ServerItem.Tests-", StringComparison.Ordinal))
            { throw new InvalidOperationException("The test archive escaped its scope."); }
            Directory.Delete(full, true);
        }
    }
}
