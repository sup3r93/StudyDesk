using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Study;

/// <summary>Contains only explicit user-approved creation values, never live native controls.</summary>
internal sealed record ItemCreationRequest(Guid SpaceId, Guid? ParentId, string Title, string ItemKind, string ContentJson);
/// <summary>Pairs a supported initial document structure with its localized resource caption.</summary>
internal sealed record ItemTemplateOption(string Id, string LabelKey);
/// <summary>Provides an existing folder destination without allowing legacy note parents for newly created items.</summary>
internal sealed record FolderDestination(Guid? Id, string Label);

/// <summary>Defines supported creation types and simple empty study structures without clinical content.</summary>
internal static class ItemCreationModel
{
    internal static IReadOnlyList<string> Kinds { get; } = [PageItemKinds.Folder, PageItemKinds.Page, PageItemKinds.Procedure, PageItemKinds.Diagram, PageItemKinds.Note];

    /// <summary>Restricts templates to the actual selected kind; folders have no editable document template.</summary>
    internal static IReadOnlyList<ItemTemplateOption> Templates(string kind) => kind switch
    {
        PageItemKinds.Folder => [new("none", "create.noTemplate")],
        PageItemKinds.Page => [new("blank", "create.blank"), new("structured", "create.structuredPage")],
        PageItemKinds.Procedure => [new("blank", "create.blank"), new("procedure", "create.procedureTemplate")],
        PageItemKinds.Diagram => [new("blank", "create.blank"), new("process", "create.diagramProcess"), new("cycle", "create.diagramCycle"), new("hierarchy", "create.diagramHierarchy"), new("list", "create.diagramList")],
        PageItemKinds.Note => [new("blank", "create.blank"), new("lecture", "create.lectureTemplate")],
        _ => throw new ArgumentException("The selected item kind is unsupported.", nameof(kind)),
    };

    /// <summary>Builds only ordinary supported rich-text nodes; no simulated graph, clinical answers or invented sample notes.</summary>
    internal static string CreateContent(string kind, string templateId, Func<string, string> translate)
    {
        if (!Templates(kind).Any(value => value.Id == templateId))
        {
            throw new ArgumentException("The template does not match the item kind.", nameof(templateId));
        }

        if (kind == PageItemKinds.Folder)
        {
            return PageItemKinds.EmptyFolderContentJson;
        }

        List<object> content = [];
        if (kind == PageItemKinds.Diagram && templateId != "blank")
        {
            string first = Guid.NewGuid().ToString("N");
            string second = Guid.NewGuid().ToString("N");
            content.Add(new
            {
                type = "guidedDiagram",
                attrs = new
                {
                    kind = templateId,
                    elements = new[]
            {
                new { id = first, label = string.Empty, parentId = (string?)null },
                new { id = second, label = string.Empty, parentId = templateId == "hierarchy" ? first : null },
            }
                }
            });
        }
        string[] sections = templateId switch
        {
            "lecture" => ["template.topic", "template.notes", "template.summary", "template.questions"],
            "structured" => ["template.overview", "template.keyPoints", "template.references"],
            "procedure" => ["template.preparation", "template.execution", "template.documentation"],
            _ => [],
        };
        foreach (string key in sections)
        {
            content.Add(new { type = "heading", attrs = new { level = 2 }, content = new[] { new { type = "text", text = translate(key) } } });
            if (templateId == "procedure")
            {
                content.Add(new { type = "taskList", content = new[] { new { type = "taskItem", attrs = new { @checked = false }, content = new[] { new { type = "paragraph" } } } } });
            }
            else
            {
                content.Add(new { type = "paragraph" });
            }
        }
        if (content.Count == 0 || kind == PageItemKinds.Diagram)
        {
            content.Add(new { type = "paragraph" });
        }

        return JsonSerializer.Serialize(new { type = "doc", content });
    }

    /// <summary>Offers only active real folders in the selected space, using bounded ancestor captions for display.</summary>
    internal static IReadOnlyList<FolderDestination> Destinations(IReadOnlyList<PageDto> pages, Guid spaceId, string rootLabel)
    {
        Dictionary<Guid, PageDto> folders = pages.GroupBy(page => page.Id).Select(group => group.OrderByDescending(page => page.Version).ThenByDescending(page => page.UpdatedAt).First())
            .Where(page => page.SpaceId == spaceId && !page.IsTrashed && page.ItemKind == PageItemKinds.Folder).ToDictionary(page => page.Id);
        List<FolderDestination> result = [new(null, rootLabel)];
        foreach (PageDto folder in folders.Values)
        {
            List<string> names = [folder.Title];
            HashSet<Guid> visited = [folder.Id];
            Guid? parent = folder.ParentId;
            while (parent is Guid id && folders.TryGetValue(id, out PageDto? ancestor) && visited.Add(id) && names.Count < 16)
            {
                names.Add(ancestor.Title);
                parent = ancestor.ParentId;
            }
            names.Reverse();
            result.Add(new(folder.Id, string.Join(" / ", names)));
        }
        return [result[0], .. result.Skip(1).OrderBy(value => value.Label, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Folders and trashed records are never eligible for the document editor.</summary>
    internal static bool CanEditDocument(PageDto page) => !page.IsTrashed && PageItemKinds.IsKnown(page.ItemKind) && page.ItemKind != PageItemKinds.Folder;
}
