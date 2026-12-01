using System.Text.Json;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core.Tests.Export;

internal static class ExportFixtures
{
    internal static PageDto Page(string json) => new(Guid.NewGuid(), Guid.NewGuid(), null, "Appunti Ω 🩺", json, 7, false,
        new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
    internal static object Text(string text, params object[] marks) => new { type = "text", text, marks };
    internal static object Paragraph(params object[] content) => new { type = "paragraph", content };
    internal static string Document(params object[] content) => JsonSerializer.Serialize(new { type = "doc", content });
    internal static string NestedLists(int depth, string text)
    {
        object block = Paragraph(Text(text));
        for (int index = 0; index < depth; index++)
        {
            block = new { type = "bulletList", content = new[] { new { type = "listItem", content = new[] { Paragraph(), block } } } };
        }
        return Document(block);
    }
}
