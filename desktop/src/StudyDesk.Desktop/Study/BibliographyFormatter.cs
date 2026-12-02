using System.Globalization;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop.Study;

/// <summary>Builds plain-text references from user-supplied fields without claiming a citation standard or clinical review.</summary>
internal static class BibliographyFormatter
{
    /// <summary>Formats one reference, retaining the user's author order and source identifiers.</summary>
    internal static string Format(PageSourceDto source)
    {
        ArgumentNullException.ThrowIfNull(source);
        List<string> parts = [];
        if (!string.IsNullOrWhiteSpace(source.Authors))
        {
            parts.Add(source.Authors);
        }

        if (source.PublicationYear is int year)
        {
            parts.Add("(" + year.ToString(CultureInfo.InvariantCulture) + ")");
        }

        parts.Add(source.Title);
        if (!string.IsNullOrWhiteSpace(source.Publisher))
        {
            parts.Add(source.Publisher);
        }

        if (!string.IsNullOrWhiteSpace(source.Pages))
        {
            parts.Add(LocalizationService.Instance.Format("source.pagesCitation", source.Pages));
        }

        if (!string.IsNullOrWhiteSpace(source.Doi))
        {
            parts.Add("DOI: " + source.Doi);
        }

        if (!string.IsNullOrWhiteSpace(source.Url))
        {
            parts.Add(source.Url);
        }

        if (source.AccessedOn is DateOnly date)
        {
            parts.Add(LocalizationService.Instance.Format("source.accessedCitation", date.ToDateTime(TimeOnly.MinValue)));
        }

        return string.Join(". ", parts);
    }

    /// <summary>Allows external navigation only for an explicit absolute web link or a DOI at the fixed resolver.</summary>
    internal static Uri? GetExternalUri(PageSourceDto source)
    {
        string candidate = !string.IsNullOrWhiteSpace(source.Url) ? source.Url
            : !string.IsNullOrWhiteSpace(source.Doi) ? "https://doi.org/" + Uri.EscapeDataString(source.Doi) : string.Empty;
        return candidate.Length != 0 && StudyDataCodec.IsSafeSourceUrl(candidate) && Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri)
            ? uri : null;
    }
}
