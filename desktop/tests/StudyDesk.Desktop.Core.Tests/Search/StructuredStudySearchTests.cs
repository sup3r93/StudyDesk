using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Search;
using Xunit;

namespace StudyDesk.Desktop.Core.Tests.Search;

/// <summary>Checks that handwritten structured study text is searchable without exposing node configuration as content.</summary>
public sealed class StructuredStudySearchTests
{
    /// <summary>Questions, answers and diagram labels participate in body search, but their identifiers and layout do not.</summary>
    [Fact]
    public void SavedStudyTextIsSearchableWithoutTechnicalAttributes()
    {
        string body = JsonSerializer.Serialize(new
        {
            type = "doc",
            content = new object[]
            {
                new { type = "questionAnswer", attrs = new { question = "Explain the concept", answer = "Handwritten explanation", technical = "private-field-marker" } },
                new { type = "guidedDiagram", attrs = new { kind = "process", elements = new[] { new { id = "technical-identity-marker", label = "First phase", parentId = (string?)null } } } },
            },
        });
        PageDto page = new(Guid.NewGuid(), Guid.NewGuid(), null, "Study note", body, 1, false, DateTimeOffset.UtcNow);
        Assert.Single(PageSearch.Search([page], "handwritten"));
        Assert.Single(PageSearch.Search([page], "explain"));
        Assert.Single(PageSearch.Search([page], "first phase"));
        Assert.Empty(PageSearch.Search([page], "technical-identity"));
        Assert.Empty(PageSearch.Search([page], "private-field"));
        Assert.Empty(PageSearch.Search([page], "process"));
    }

    /// <summary>Oversized or unexpected structured fields are ignored rather than interpreted or exposed as a raw JSON snippet.</summary>
    [Fact]
    public void UnsupportedStructuredAttributesDoNotBecomeSearchableText()
    {
        string body = JsonSerializer.Serialize(new
        {
            type = "doc",
            content = new object[]
            {
                new { type = "unknownFutureNode", attrs = new { question = "Future hidden value", answer = "Future hidden answer" } },
                new { type = "questionAnswer", attrs = new { question = "x" + new string('x', 2000), answer = "Visible answer" } },
            },
        });
        PageDto page = new(Guid.NewGuid(), Guid.NewGuid(), null, "Study note", body, 1, false, DateTimeOffset.UtcNow);
        Assert.Empty(PageSearch.Search([page], "future hidden"));
        Assert.Empty(PageSearch.Search([page], new string('x', 100)));
        Assert.Single(PageSearch.Search([page], "visible answer"));
    }
}
