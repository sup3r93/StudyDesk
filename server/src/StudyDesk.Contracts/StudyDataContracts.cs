using System.Text.Json;

namespace StudyDesk.Contracts;

/// <summary>Owner-private study state; sharing must project this out before guest access is enabled.</summary>
public sealed record StudyProgressDto
{
    /// <summary>One of not_started, in_progress, to_review or completed.</summary>
    public string Status { get; init; } = "not_started";
    /// <summary>Locally recorded completion percentage, from zero through one hundred.</summary>
    public int Percent { get; init; }
    /// <summary>Optional calendar date selected for the next review.</summary>
    public DateOnly? NextReviewDate { get; init; }
    /// <summary>Optional instant when the owner last marked a review complete.</summary>
    public DateTimeOffset? LastReviewedAt { get; init; }
}

/// <summary>A user-supplied reference, never an assertion that a clinical source has been verified.</summary>
public sealed record PageSourceDto
{
    /// <summary>Stable identifier within this page's reference list.</summary>
    public Guid Id { get; init; }
    /// <summary>Reference category: web, book, article, video, lecture or other.</summary>
    public string Kind { get; init; } = "web";
    /// <summary>Required reference title.</summary>
    public string Title { get; init; } = "";
    /// <summary>Optional author names supplied by the owner.</summary>
    public string Authors { get; init; } = "";
    /// <summary>Optional publisher or institution.</summary>
    public string Publisher { get; init; } = "";
    /// <summary>Optional publication year, from one through 9999.</summary>
    public int? PublicationYear { get; init; }
    /// <summary>Optional absolute HTTP or HTTPS address; never fetched by the server.</summary>
    public string Url { get; init; } = "";
    /// <summary>Optional DOI supplied as reference text.</summary>
    public string Doi { get; init; } = "";
    /// <summary>Optional page or section reference.</summary>
    public string Pages { get; init; } = "";
    /// <summary>Optional calendar date on which the owner consulted the reference.</summary>
    public DateOnly? AccessedOn { get; init; }
    /// <summary>Optional owner-written notes about the source.</summary>
    public string Notes { get; init; } = "";
}

/// <summary>Versioned native study metadata kept outside the embedded editor document.</summary>
public sealed record PageStudyDataDto
{
    /// <summary>Supported editable metadata format version.</summary>
    public int FormatVersion { get; init; } = 1;
    /// <summary>Owner-private study progress.</summary>
    public StudyProgressDto Progress { get; init; } = new();
    /// <summary>Ordered reference list with stable, unique identifiers.</summary>
    public IReadOnlyList<PageSourceDto> Sources { get; init; } = [];
}
