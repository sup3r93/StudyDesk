using System.Collections.ObjectModel;
using StudyDesk.Contracts;

namespace StudyDesk.Desktop.Core.Storage;

/// <summary>Describes one local revision without loading its document payload.</summary>
/// <param name="Version">Positive local revision version.</param>
/// <param name="RecordedAtUtc">Canonical UTC instant recorded by the local store.</param>
public sealed record PageRevisionSummary(long Version, DateTimeOffset RecordedAtUtc);

/// <summary>Contains one bounded immutable page of newest-first local revision summaries.</summary>
public sealed record PageRevisionPage
{
    /// <summary>Copies the visible summaries so callers cannot mutate the returned collection.</summary>
    public PageRevisionPage(IReadOnlyList<PageRevisionSummary> items, long? nextBeforeVersion)
    {
        ArgumentNullException.ThrowIfNull(items);
        Items = new ReadOnlyCollection<PageRevisionSummary>(items.ToList());
        NextBeforeVersion = nextBeforeVersion;
    }

    /// <summary>Gets at most the requested number of newest-first summaries.</summary>
    public IReadOnlyList<PageRevisionSummary> Items { get; }
    /// <summary>Gets the exclusive cursor for older revisions, present only when another revision exists.</summary>
    public long? NextBeforeVersion { get; }
}

/// <summary>Retains the original stored JSON text alongside a read-only preview DTO.</summary>
/// <param name="Revision">Exact local revision identity and recording time.</param>
/// <param name="Page">Preview only; future metadata and categories are retained without reinterpretation.</param>
/// <param name="PayloadJson">Original stored JSON text, including whitespace, escaping and unknown fields.</param>
public sealed record PageRevisionDetail(PageRevisionSummary Revision, PageDto Page, string PayloadJson);
