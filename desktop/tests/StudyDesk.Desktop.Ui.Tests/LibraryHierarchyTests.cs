using System.Xml.Linq;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Editor;
using StudyDesk.Desktop.Study;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks hierarchy, legacy preservation and folder presentation without creating interactive surfaces.</summary>
public sealed class LibraryHierarchyTests
{
    private static readonly DateTimeOffset Updated = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    /// <summary>Real parent identities produce space/folder/subfolder/item nesting.</summary>
    [Fact]
    public void BuildsNestedFoldersAndItemsWithTheirRealIdentities()
    {
        SpaceDto space = Space();
        PageDto folder = Page(space.Id, PageItemKinds.Folder);
        PageDto child = Page(space.Id, PageItemKinds.Folder, folder.Id);
        PageDto note = Page(space.Id, PageItemKinds.Note, child.Id);
        LibraryTreeNode root = Assert.Single(LibraryHierarchy.Build([space], [note, folder, child]));
        LibraryTreeNode first = Assert.Single(root.Children);
        Assert.Equal(folder, first.Item);
        Assert.True(first.IsFolder);
        Assert.True(first.CanCreateChildren);
        Assert.Equal(note, Assert.Single(Assert.Single(first.Children).Children).Item);
        Assert.DoesNotContain(LibraryHierarchy.Flatten([root]), node => node.HasHierarchyWarning);
    }

    /// <summary>Missing or foreign parents remain visible under their original space without changing the stored parent.</summary>
    [Fact]
    public void MissingAndCrossSpaceParentsAreDisplayedWithoutChangingData()
    {
        SpaceDto first = Space();
        SpaceDto second = Space();
        PageDto foreignFolder = Page(second.Id, PageItemKinds.Folder);
        PageDto missing = Page(first.Id, PageItemKinds.Note, Guid.NewGuid());
        PageDto foreign = Page(first.Id, PageItemKinds.Page, foreignFolder.Id);
        var roots = LibraryHierarchy.Build([first, second], [foreignFolder, missing, foreign]);
        LibraryTreeNode shown = roots.Single(node => node.Space.Id == first.Id);
        Assert.Equal(2, shown.Children.Count);
        Assert.All(shown.Children, node => Assert.True(node.HasHierarchyWarning));
        Assert.Equal(missing.ParentId, shown.Children.Single(node => node.Item!.Id == missing.Id).Item!.ParentId);
        Assert.Equal(foreignFolder.Id, shown.Children.Single(node => node.Item!.Id == foreign.Id).Item!.ParentId);
    }

    /// <summary>Self-links and cycles are broken only in the projection; each original record remains reachable once.</summary>
    [Fact]
    public void CyclesCannotHideItemsOrCreateRecursiveDisplayLoops()
    {
        SpaceDto space = Space();
        PageDto first = Page(space.Id, PageItemKinds.Folder);
        PageDto second = Page(space.Id, PageItemKinds.Folder, first.Id);
        first = first with { ParentId = second.Id };
        PageDto self = Page(space.Id, PageItemKinds.Folder);
        self = self with { ParentId = self.Id };
        PageDto child = Page(space.Id, PageItemKinds.Note, second.Id);
        var roots = LibraryHierarchy.Build([space], [first, second, self, child]);
        LibraryTreeNode[] nodes = LibraryHierarchy.Flatten(roots).Where(node => !node.IsSpace).ToArray();
        Assert.Equal(4, nodes.Length);
        Assert.Equal(4, nodes.Select(node => node.Item!.Id).Distinct().Count());
        Assert.All(nodes.Where(node => node.Item!.Id != child.Id), node => Assert.True(node.HasHierarchyWarning));
        Assert.Equal(second.Id, nodes.Single(node => node.Item!.Id == first.Id).Item!.ParentId);
    }

    /// <summary>Old page-parent relationships remain visible, but new children are offered only for genuine folders.</summary>
    [Fact]
    public void LegacyDocumentParentsRemainVisibleWithoutBecomingFolders()
    {
        SpaceDto space = Space();
        PageDto parent = Page(space.Id, PageItemKinds.Note);
        PageDto child = Page(space.Id, PageItemKinds.Note, parent.Id);
        LibraryTreeNode legacy = Assert.Single(Assert.Single(LibraryHierarchy.Build([space], [parent, child])).Children);
        Assert.False(legacy.IsFolder);
        Assert.False(legacy.CanCreateChildren);
        Assert.Equal(child, Assert.Single(legacy.Children).Item);
    }

    /// <summary>Expansion and selected item state survive projection refresh, including collapsed spaces.</summary>
    [Fact]
    public void PreservesExpansionAndSelectionWithoutMutatingAnItem()
    {
        SpaceDto space = Space();
        PageDto folder = Page(space.Id, PageItemKinds.Folder);
        PageDto child = Page(space.Id, PageItemKinds.Note, folder.Id);
        var roots = LibraryHierarchy.Build([space], [folder, child], new HashSet<Guid> { folder.Id }, selectedItem: child.Id);
        Assert.True(roots[0].IsExpanded);
        Assert.False(Assert.Single(LibraryHierarchy.Build([space], [folder, child], new HashSet<Guid>())).IsExpanded);
        LibraryTreeNode[] nodes = LibraryHierarchy.Flatten(roots).ToArray();
        Assert.True(nodes.Single(node => node.Item?.Id == folder.Id).IsExpanded);
        Assert.Equal(child.Id, Assert.Single(nodes, node => node.IsSelected).Item!.Id);
        Assert.Equal(folder.Id, child.ParentId);
    }

    /// <summary>The latest copy wins and archived records do not reappear in the active hierarchy.</summary>
    [Fact]
    public void ExcludesTrashedAndDuplicateVersions()
    {
        SpaceDto space = Space();
        PageDto old = Page(space.Id, PageItemKinds.Note);
        PageDto latest = old with { Version = 2, Title = "Latest" };
        PageDto trash = Page(space.Id, PageItemKinds.Folder) with { IsTrashed = true };
        var roots = LibraryHierarchy.Build([space], [old, latest, trash]);
        Assert.Equal(latest, Assert.Single(roots[0].Children).Item);
    }

    /// <summary>The newest space/item tombstone wins before active filtering, including moved or retyped records.</summary>
    [Fact]
    public void LatestArchivedVersionsCannotResurrectTreeNodesOrCreationDestinations()
    {
        SpaceDto space = Space();
        PageDto folder = Page(space.Id, PageItemKinds.Folder);
        PageDto archived = folder with { Version = 2, IsTrashed = true };
        Assert.Empty(Assert.Single(LibraryHierarchy.Build([space], [folder, archived])).Children);
        Assert.Empty(LibraryHierarchy.Build([space, space with { Version = 2, IsTrashed = true }], [folder]));
        Assert.Single(ItemCreationModel.Destinations([folder, archived], space.Id, "Root"));
        Assert.Single(ItemCreationModel.Destinations([folder, folder with { Version = 2, SpaceId = Guid.NewGuid() }], space.Id, "Root"));
        Assert.Single(ItemCreationModel.Destinations([folder, folder with { Version = 2, ItemKind = PageItemKinds.Note }], space.Id, "Root"));
    }

    /// <summary>Native indentation cannot produce NaN, infinite, negative or unusably small tree header widths.</summary>
    [Theory]
    [InlineData(252, 0, 198)]
    [InlineData(252, 3, 159)]
    [InlineData(252, 3000, 104)]
    [InlineData(-1, -3, 104)]
    [InlineData(double.NaN, 0, 146)]
    [InlineData(double.PositiveInfinity, 0, 146)]
    public void TreeHeaderWidthStaysFiniteAndReadable(double width, int depth, double expected)
    {
        LibraryTreeHeaderWidthConverter converter = new();
        Assert.Equal(expected, converter.Convert([width, depth], typeof(double), null!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.All(converter.ConvertBack(120d, [typeof(double), typeof(int)], null!, System.Globalization.CultureInfo.InvariantCulture),
            value => Assert.Same(System.Windows.DependencyProperty.UnsetValue, value));
    }

    /// <summary>Large imported chains are enumerated iteratively rather than recursively.</summary>
    [Fact]
    public void DeepStructuresAndCancellationDoNotRequireRecursiveTraversal()
    {
        SpaceDto space = Space();
        List<PageDto> items = [];
        Guid? previous = null;
        for (int index = 0; index < 3000; index++)
        {
            PageDto folder = Page(space.Id, PageItemKinds.Folder, previous);
            items.Add(folder);
            previous = folder.Id;
        }
        Assert.Equal(3001, LibraryHierarchy.Flatten(LibraryHierarchy.Build([space], items)).Count());
        using CancellationTokenSource canceled = new();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => LibraryHierarchy.Build([space], items, cancellationToken: canceled.Token));
    }

    /// <summary>The actual folder surface has no text editor, text box or study tabs.</summary>
    [Fact]
    public void FolderSurfaceContainsOnlyContainerControlsAndNoSpaceComboBoxRemains()
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument source = XDocument.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "TestSources", "MainWindow.xaml"));
        XElement folder = source.Descendants().Single(node => (string?)node.Attribute(xaml + "Name") == "FolderWorkspace");
        Assert.DoesNotContain(folder.Descendants(), node => node.Name.LocalName is "TextBox" or "PackagedEditorBrowser" or "TabControl");
        Assert.DoesNotContain(source.Descendants(), node => (string?)node.Attribute(xaml + "Name") == "SpacePicker");
        Assert.Contains(source.Descendants(), node => node.Name.LocalName == "TreeView" && (string?)node.Attribute(xaml + "Name") == "LibraryTree");
    }

    /// <summary>Creates an isolated synthetic space contract.</summary>
    private static SpaceDto Space() => new(Guid.NewGuid(), "Synthetic space", 1, false, Updated);
    /// <summary>Creates a typed synthetic item without personal or clinical content.</summary>
    private static PageDto Page(Guid spaceId, string kind, Guid? parentId = null) =>
        new(Guid.NewGuid(), spaceId, parentId, "Synthetic item", kind == PageItemKinds.Folder ? PageItemKinds.EmptyFolderContentJson : "{\"type\":\"doc\"}", 1, false, Updated) { ItemKind = kind };
}

/// <summary>Checks type/template mapping and eligible parent selection without opening the creation dialog.</summary>
public sealed class ItemCreationModelTests
{
    /// <summary>Every displayed category maps exactly to the supported wire kind.</summary>
    [Fact]
    public void CategoryMappingAndTemplateContentAreSupportedAndComplete()
    {
        Assert.Equal(new[] { PageItemKinds.Folder, PageItemKinds.Page, PageItemKinds.Procedure, PageItemKinds.Diagram, PageItemKinds.Note }, ItemCreationModel.Kinds);
        foreach (string kind in ItemCreationModel.Kinds)
        {
            Assert.True(PageItemKinds.IsKnown(kind));
            foreach (ItemTemplateOption template in ItemCreationModel.Templates(kind))
            {
                DocumentPolicy.Validate(ItemCreationModel.CreateContent(kind, template.Id, key => key));
            }
        }
        Assert.Throws<ArgumentException>(() => ItemCreationModel.CreateContent(PageItemKinds.Folder, "lecture", key => key));
        Assert.Throws<ArgumentException>(() => ItemCreationModel.Templates("future"));
    }

    /// <summary>A folder receives only the canonical empty container body and cannot enter edit mode.</summary>
    [Fact]
    public void FolderCannotBecomeAnEditableDocument()
    {
        PageDto folder = new(Guid.NewGuid(), Guid.NewGuid(), null, "Container", PageItemKinds.EmptyFolderContentJson, 1, false, DateTimeOffset.UtcNow) { ItemKind = PageItemKinds.Folder };
        Assert.Equal(PageItemKinds.EmptyFolderContentJson, ItemCreationModel.CreateContent(PageItemKinds.Folder, "none", key => key));
        Assert.False(ItemCreationModel.CanEditDocument(folder));
        Assert.True(ItemCreationModel.CanEditDocument(folder with { ItemKind = PageItemKinds.Note }));
        Assert.False(ItemCreationModel.CanEditDocument(folder with { ItemKind = PageItemKinds.Note, IsTrashed = true }));
        Assert.False(ItemCreationModel.CanEditDocument(folder with { ItemKind = "future" }));
    }

    /// <summary>Diagram templates contain actual supported diagram nodes with empty labels and valid parent identities.</summary>
    [Theory]
    [InlineData("process")]
    [InlineData("cycle")]
    [InlineData("hierarchy")]
    [InlineData("list")]
    public void DiagramTemplatesHaveRealStructuredAttributes(string kind)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(ItemCreationModel.CreateContent(PageItemKinds.Diagram, kind, key => key));
        var node = document.RootElement.GetProperty("content")[0];
        Assert.Equal("guidedDiagram", node.GetProperty("type").GetString());
        var attributes = node.GetProperty("attrs");
        Assert.Equal(kind, attributes.GetProperty("kind").GetString());
        var elements = attributes.GetProperty("elements").EnumerateArray().ToArray();
        Assert.Equal(2, elements.Length);
        Assert.All(elements, element => Assert.Equal(string.Empty, element.GetProperty("label").GetString()));
        Assert.All(elements, element => Assert.True(Guid.TryParseExact(element.GetProperty("id").GetString(), "N", out _)));
        Assert.Equal(kind == "hierarchy" ? elements[0].GetProperty("id").GetString() : null, elements[1].GetProperty("parentId").GetString());
    }

    /// <summary>New parent choices exclude legacy document parents, trashed folders and other spaces.</summary>
    [Fact]
    public void DestinationChoicesContainOnlyActiveFoldersInTheSelectedSpace()
    {
        Guid space = Guid.NewGuid();
        PageDto folder = new(Guid.NewGuid(), space, null, "Folder", PageItemKinds.EmptyFolderContentJson, 1, false, DateTimeOffset.UtcNow) { ItemKind = PageItemKinds.Folder };
        PageDto nested = folder with { Id = Guid.NewGuid(), ParentId = folder.Id, Title = "Nested" };
        var destinations = ItemCreationModel.Destinations([folder, nested, folder with { Id = Guid.NewGuid(), IsTrashed = true }, folder with { Id = Guid.NewGuid(), SpaceId = Guid.NewGuid() }, folder with { Id = Guid.NewGuid(), ItemKind = PageItemKinds.Note }], space, "Root");
        Assert.Equal(3, destinations.Count);
        Assert.Null(destinations[0].Id);
        Assert.Equal("Folder / Nested", destinations.Single(value => value.Id == nested.Id).Label);
    }

    /// <summary>Folders do not inflate Home note, study-completion or review statistics.</summary>
    [Fact]
    public void DashboardCountsDocumentsSeparatelyFromFolders()
    {
        SpaceDto space = new(Guid.NewGuid(), "Space", 1, false, DateTimeOffset.UtcNow);
        PageDto folder = new(Guid.NewGuid(), space.Id, null, "Folder", PageItemKinds.EmptyFolderContentJson, 1, false, DateTimeOffset.UtcNow) { ItemKind = PageItemKinds.Folder };
        PageDto note = folder with { Id = Guid.NewGuid(), ItemKind = PageItemKinds.Note, ParentId = folder.Id };
        DashboardSummary summary = DashboardSummary.Create([space], [folder, note], DateOnly.FromDateTime(DateTime.Today));
        Assert.Equal(1, summary.NoteCount);
        Assert.Equal(note, Assert.Single(summary.RecentPages));
        Assert.Equal(1, Assert.Single(summary.Spaces).NoteCount);
    }
}
