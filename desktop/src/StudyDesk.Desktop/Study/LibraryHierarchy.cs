using System.ComponentModel;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Study;

/// <summary>Projects the authorized archive into an acyclic display tree without rewriting legacy parent IDs.</summary>
internal static class LibraryHierarchy
{
    /// <summary>Shows every active item once; missing/foreign parents and cycles remain accessible at space level.</summary>
    internal static IReadOnlyList<LibraryTreeNode> Build(IReadOnlyList<SpaceDto> spaces, IReadOnlyList<PageDto> pages,
        IReadOnlySet<Guid>? expanded = null, Guid? selectedItem = null, Guid? selectedSpace = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SpaceDto[] active = spaces.GroupBy(value => value.Id)
            .Select(group => group.OrderByDescending(value => value.Version).First()).Where(value => !value.IsTrashed).OrderBy(value => value.Title, StringComparer.OrdinalIgnoreCase).ToArray();
        Dictionary<Guid, LibraryTreeNode> roots = active.ToDictionary(value => value.Id, value => new LibraryTreeNode(value, null)
        { IsExpanded = expanded is null || expanded.Contains(value.Id), IsSelected = selectedItem is null && selectedSpace == value.Id });
        Dictionary<Guid, LibraryTreeNode> nodes = pages.GroupBy(value => value.Id).Select(group => group.OrderByDescending(value => value.Version).ThenByDescending(value => value.UpdatedAt).First())
            .Where(value => !value.IsTrashed && roots.ContainsKey(value.SpaceId))
            .ToDictionary(value => value.Id, value => new LibraryTreeNode(roots[value.SpaceId].Space, value)
            { IsExpanded = expanded?.Contains(value.Id) == true, IsSelected = selectedItem == value.Id });
        Dictionary<Guid, Guid?> parents = [];
        foreach ((Guid id, LibraryTreeNode node) in nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Guid? parentId = node.Item!.ParentId;
            bool valid = parentId.HasValue && nodes.TryGetValue(parentId.Value, out LibraryTreeNode? parent) && parent.Space.Id == node.Space.Id;
            parents[id] = valid ? parentId : null;
            node.HasHierarchyWarning = parentId.HasValue && !valid;
        }
        HashSet<Guid> completed = [];
        foreach (Guid start in nodes.Keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (completed.Contains(start))
            {
                continue;
            }

            List<Guid> path = [];
            Dictionary<Guid, int> positions = [];
            Guid? next = start;
            while (next is Guid id && !completed.Contains(id))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (positions.TryGetValue(id, out int first))
                {
                    foreach (Guid cycle in path.Skip(first))
                    {
                        parents[cycle] = null;
                        nodes[cycle].HasHierarchyWarning = true;
                    }
                    break;
                }
                positions[id] = path.Count;
                path.Add(id);
                next = parents[id];
            }
            completed.UnionWith(path);
        }
        foreach (LibraryTreeNode node in nodes.Values.OrderBy(value => value.IsFolder ? 0 : 1).ThenBy(value => value.Title, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            LibraryTreeNode parent = parents[node.Item!.Id] is Guid parentId ? nodes[parentId] : roots[node.Space.Id];
            parent.Add(node);
        }
        foreach (LibraryTreeNode node in Flatten(active.Select(value => roots[value.Id])))
        {
            foreach (LibraryTreeNode child in node.Children)
            {
                child.Depth = node.Depth + 1;
            }
        }
        if (selectedItem is Guid selected && nodes.TryGetValue(selected, out LibraryTreeNode? selectedNode))
        {
            roots[selectedNode.Space.Id].IsExpanded = true;
            Guid? ancestor = parents[selected];
            while (ancestor is Guid id)
            {
                nodes[id].IsExpanded = true;
                ancestor = parents[id];
            }
        }
        return active.Select(value => roots[value.Id]).ToArray();
    }

    /// <summary>Enumerates without recursion so deep imported structures cannot overflow the native stack.</summary>
    internal static IEnumerable<LibraryTreeNode> Flatten(IEnumerable<LibraryTreeNode> roots)
    {
        Stack<LibraryTreeNode> remaining = new(roots.Reverse());
        while (remaining.TryPop(out LibraryTreeNode? node))
        {
            yield return node;
            foreach (LibraryTreeNode child in node.Children.Reverse())
            {
                remaining.Push(child);
            }
        }
    }
}

/// <summary>Exposes only readable item fields and UI selection/expansion state to the native tree.</summary>
internal sealed class LibraryTreeNode(SpaceDto space, PageDto? item) : INotifyPropertyChanged
{
    private readonly List<LibraryTreeNode> children = [];
    private bool expanded;
    private bool selected;
    public SpaceDto Space { get; } = space;
    public PageDto? Item { get; } = item;
    public string Title => Item?.Title ?? Space.Title;
    public int Depth { get; internal set; }
    public bool IsSpace => Item is null;
    public bool IsFolder => Item?.ItemKind == PageItemKinds.Folder;
    public bool CanCreateChildren => IsSpace || IsFolder;
    public bool HasHierarchyWarning { get; internal set; }
    public IReadOnlyList<LibraryTreeNode> Children => children;
    public string IconPath => IsSpace ? "M 2,3 L 9,3 L 12,5 L 15,3 L 22,3 L 22,19 L 15,19 L 12,21 L 9,19 L 2,19 Z M 12,5 L 12,21"
        : IsFolder ? "M 2,5 L 9,5 L 12,8 L 22,8 L 22,21 L 2,21 Z M 2,8 L 2,3 L 10,3 L 13,6 L 21,6"
        : "M 6,2 L 15,2 L 20,7 L 20,22 L 6,22 Z M 15,2 L 15,7 L 20,7 M 9,11 L 17,11 M 9,15 L 17,15";
    public bool IsExpanded { get => expanded; set { if (expanded == value) { return; } expanded = value; PropertyChanged?.Invoke(this, new(nameof(IsExpanded))); } }
    public bool IsSelected { get => selected; set { if (selected == value) { return; } selected = value; PropertyChanged?.Invoke(this, new(nameof(IsSelected))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>Adds a previously cycle-checked child during one immutable tree projection.</summary>
    internal void Add(LibraryTreeNode child) => children.Add(child);
    /// <summary>Provides a title-only fallback rather than record serialization for native controls.</summary>
    public override string ToString() => Title;
}
