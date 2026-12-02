using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core.Graph;

/// <summary>Represents an existing authorized note; degree counts real directed note relationships.</summary>
/// <param name="Page">Original record, retained without rewriting its body or metadata.</param>
/// <param name="Degree">Number of incoming and outgoing unique relationships.</param>
public sealed record NoteGraphNode(PageDto Page, int Degree);

/// <summary>Represents one explicit directed link between two existing notes.</summary>
/// <param name="SourceId">The page that contains the internal note-link mark.</param>
/// <param name="TargetId">The canonical page identity recorded in that mark.</param>
public sealed record NoteGraphEdge(Guid SourceId, Guid TargetId);

/// <summary>Contains a bounded graph and honest counts for omitted or unreadable data.</summary>
/// <param name="Nodes">Visible real notes, including isolated notes.</param>
/// <param name="Edges">Unique directed links whose two endpoints are visible.</param>
/// <param name="MissingLinks">Explicit links to absent, trashed, excluded or filtered notes.</param>
/// <param name="UnreadableDocuments">Notes whose bodies could not be safely parsed.</param>
/// <param name="IsTruncated">Whether the declared node or relationship bound omitted data.</param>
public sealed record NoteGraphSnapshot(IReadOnlyList<NoteGraphNode> Nodes, IReadOnlyList<NoteGraphEdge> Edges,
    int MissingLinks, int UnreadableDocuments, bool IsTruncated);

/// <summary>Projects authorized offline records into actual note relationships without fetching any resource.</summary>
public static class NoteGraph
{
    /// <summary>Gets the deliberate native-visualization node bound.</summary>
    public const int MaximumNodes = 400;
    /// <summary>Gets the maximum number of unique visible relationships.</summary>
    public const int MaximumEdges = 4000;

    /// <summary>Filters by optional space/title while retaining isolated notes and never inferring links from folders.</summary>
    public static NoteGraphSnapshot Create(IReadOnlyList<SpaceDto> spaces, IReadOnlyList<PageDto> pages,
        Guid? spaceId = null, string query = "", CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spaces);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(query);
        if (query.Length > 200) { throw new ArgumentException("The graph query is too long.", nameof(query)); }
        cancellationToken.ThrowIfCancellationRequested();
        HashSet<Guid> authorized = spaces.Where(space => !space.IsTrashed).Select(space => space.Id).ToHashSet();
        PageDto[] matching = pages.Where(page => page is not null && authorized.Contains(page.SpaceId)
                && !page.IsTrashed && PageItemKinds.IsKnown(page.ItemKind) && !PageItemKinds.IsFolder(page.ItemKind)
                && (!spaceId.HasValue || page.SpaceId == spaceId.Value)
                && page.Title.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .GroupBy(page => page.Id).Select(group => group.OrderByDescending(page => page.Version).First())
            .OrderBy(page => page.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(page => page.Id).ToArray();
        PageDto[] visible = matching.Take(MaximumNodes).ToArray();
        HashSet<Guid> ids = visible.Select(page => page.Id).ToHashSet();
        HashSet<NoteGraphEdge> edges = [];
        int missing = 0;
        int unreadable = 0;
        bool truncated = matching.Length > MaximumNodes;
        foreach (PageDto page in visible)
        {
            cancellationToken.ThrowIfCancellationRequested();
            HashSet<Guid>? links = ReadLinks(page.ContentJson, cancellationToken);
            if (links is null) { unreadable++; continue; }
            foreach (Guid target in links)
            {
                if (!ids.Contains(target)) { missing++; continue; }
                if (edges.Count == MaximumEdges)
                {
                    truncated = true;
                    continue;
                }
                edges.Add(new(page.Id, target));
            }
        }
        Dictionary<Guid, int> degree = ids.ToDictionary(id => id, _ => 0);
        foreach (NoteGraphEdge edge in edges) { degree[edge.SourceId]++; degree[edge.TargetId]++; }
        return new(visible.Select(page => new NoteGraphNode(page, degree[page.Id])).ToArray(),
            edges.OrderBy(edge => edge.SourceId).ThenBy(edge => edge.TargetId).ToArray(), missing, unreadable, truncated);
    }

    /// <summary>Reads only canonical note-link marks from bounded rich-text JSON, never URLs or arbitrary attribute strings.</summary>
    private static HashSet<Guid>? ReadLinks(string json, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(json)) { return null; }
        try
        {
            using JsonDocument document = DocumentProjectionReader.Open(json, cancellationToken, out bool objects);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("type", out JsonElement rootType)
                || rootType.ValueKind != JsonValueKind.String || rootType.GetString() != "doc") { return null; }
            HashSet<Guid> result = [];
            Stack<(JsonElement Node, string? Parent, bool Code)> pending = new();
            pending.Push((document.RootElement, null, false));
            int traversed = 0;
            while (pending.TryPop(out var entry))
            {
                JsonElement node = entry.Node;
                cancellationToken.ThrowIfCancellationRequested();
                if (++traversed > 50000 || node.ValueKind != JsonValueKind.Object) { return null; }
                string? nodeKind = node.TryGetProperty("type", out JsonElement nodeType) && nodeType.ValueKind == JsonValueKind.String ? nodeType.GetString() : null;
                if (objects && node.TryGetProperty("marks", out JsonElement objectMarks) && objectMarks.ValueKind != JsonValueKind.Array) { return null; }
                bool objectLinkSeen = false;
                if (node.TryGetProperty("marks", out JsonElement marks) && marks.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement mark in marks.EnumerateArray())
                    {
                        if (mark.ValueKind != JsonValueKind.Object || !mark.TryGetProperty("type", out JsonElement type)
                            || type.ValueKind != JsonValueKind.String || type.GetString() != "noteLink") { continue; }
                        if (objects)
                        {
                            if (objectLinkSeen || entry.Code || entry.Parent is not ("paragraph" or "heading")
                                || nodeKind != "text" || !node.TryGetProperty("text", out JsonElement literal)
                                || literal.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(literal.GetString())
                                || node.TryGetProperty("content", out _) || !ExactFields(mark, "type", "attrs")
                                || !mark.TryGetProperty("attrs", out JsonElement objectAttributes)
                                || !ExactFields(objectAttributes, "pageId")
                                || !objectAttributes.TryGetProperty("pageId", out JsonElement objectTarget)
                                || objectTarget.ValueKind != JsonValueKind.String) { return null; }
                            string? objectRaw = objectTarget.GetString();
                            if (!Guid.TryParseExact(objectRaw, "D", out Guid objectId) || objectId == Guid.Empty
                                || objectId.ToString("D") != objectRaw) { return null; }
                            objectLinkSeen = true;
                            result.Add(objectId);
                            continue;
                        }
                        if (!mark.TryGetProperty("attrs", out JsonElement attributes) || attributes.ValueKind != JsonValueKind.Object
                            || !attributes.TryGetProperty("pageId", out JsonElement target) || target.ValueKind != JsonValueKind.String) { continue; }
                        string? raw = target.GetString();
                        if (Guid.TryParseExact(raw, "D", out Guid id) && id != Guid.Empty && id.ToString("D") == raw) { result.Add(id); }
                    }
                }
                if (node.TryGetProperty("content", out JsonElement children) && children.ValueKind == JsonValueKind.Array)
                {
                    if (objects && nodeKind is "image" or "equation" or "drawing" or "guidedDiagram" or "questionAnswer" or "horizontalRule" or "hardBreak" or "pageBreak" or "text") { return null; }
                    foreach (JsonElement child in children.EnumerateArray()) { pending.Push((child, nodeKind, entry.Code || nodeKind == "codeBlock")); }
                }
            }
            return result;
        }
        catch (JsonException) { return null; }
        catch (System.IO.InvalidDataException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static bool ExactFields(JsonElement value, string first, string? second = null)
    {
        if (value.ValueKind != JsonValueKind.Object) { return false; }
        int found = 0;
        foreach (JsonProperty property in value.EnumerateObject())
        {
            int bit = property.NameEquals(first) ? 1 : second is not null && property.NameEquals(second) ? 2 : 0;
            if (bit == 0 || (found & bit) != 0) { return false; }
            found |= bit;
        }
        return found == (second is null ? 1 : 3);
    }
}

/// <summary>Provides one stable, finite point in a bounded graph scene.</summary>
/// <param name="PageId">The represented page identity.</param>
/// <param name="X">Horizontal scene coordinate.</param>
/// <param name="Y">Vertical scene coordinate.</param>
public sealed record NoteGraphPoint(Guid PageId, double X, double Y);

/// <summary>Computes a small deterministic force layout away from any UI dispatcher.</summary>
public static class NoteGraphLayout
{
    /// <summary>Separates nodes and shortens real edges without network activity or persisted presentation state.</summary>
    public static IReadOnlyList<NoteGraphPoint> Create(NoteGraphSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        int count = snapshot.Nodes.Count;
        if (count > NoteGraph.MaximumNodes) { throw new ArgumentOutOfRangeException(nameof(snapshot)); }
        if (count == 0) { return []; }
        double[] x = new double[count], y = new double[count];
        Dictionary<Guid, int> indexes = new();
        for (int i = 0; i < count; i++)
        {
            double angle = i * Math.PI * 2 / count;
            x[i] = 600 + 330 * Math.Cos(angle);
            y[i] = 400 + 260 * Math.Sin(angle);
            indexes.Add(snapshot.Nodes[i].Page.Id, i);
        }
        if (count == 1) { return [new(snapshot.Nodes[0].Page.Id, 600, 400)]; }
        for (int iteration = 0; iteration < 90; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double[] dx = new double[count], dy = new double[count];
            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    double vx = x[i] - x[j], vy = y[i] - y[j];
                    double squared = Math.Max(25, vx * vx + vy * vy);
                    double force = Math.Min(8, 1800 / squared);
                    double length = Math.Sqrt(squared);
                    dx[i] += vx / length * force; dy[i] += vy / length * force;
                    dx[j] -= vx / length * force; dy[j] -= vy / length * force;
                }
            }
            foreach (NoteGraphEdge edge in snapshot.Edges)
            {
                if (!indexes.TryGetValue(edge.SourceId, out int i) || !indexes.TryGetValue(edge.TargetId, out int j) || i == j) { continue; }
                double vx = x[j] - x[i], vy = y[j] - y[i];
                double distance = Math.Max(1, Math.Sqrt(vx * vx + vy * vy));
                double force = Math.Clamp((distance - 150) * .015, -4, 4);
                dx[i] += vx / distance * force; dy[i] += vy / distance * force;
                dx[j] -= vx / distance * force; dy[j] -= vy / distance * force;
            }
            for (int i = 0; i < count; i++)
            {
                x[i] = Math.Clamp(x[i] + dx[i] + (600 - x[i]) * .002, 60, 1140);
                y[i] = Math.Clamp(y[i] + dy[i] + (400 - y[i]) * .002, 50, 750);
            }
        }
        return snapshot.Nodes.Select((node, i) => new NoteGraphPoint(node.Page.Id, x[i], y[i])).ToArray();
    }
}
