using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudyDesk.Contracts;

/// <summary>Bounds opaque metadata and strictly validates the supported editable version without network access.</summary>
public static class StudyDataCodec
{
    /// <summary>Server capability required before synchronizing nonempty page study metadata.</summary>
    public const string Capability = "page-study-data-v1";
    /// <summary>Maximum encoded size of a metadata document.</summary>
    public const int MaximumUtf8Bytes = 64 * 1024;
    /// <summary>Maximum number of references retained on one page.</summary>
    public const int MaximumSources = 64;
    private const int MaximumDepth = 12;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = MaximumDepth,
    };

    /// <summary>Checks a bounded object envelope while preserving unknown versions as opaque data.</summary>
    public static void ValidateEnvelope(string json)
    {
        using JsonDocument document = ParseEnvelope(json);
    }

    /// <summary>Reads editable version-one metadata, rejecting unknown fields rather than silently dropping them.</summary>
    public static PageStudyDataDto Deserialize(string json)
    {
        using JsonDocument document = ParseEnvelope(json);
        RejectDuplicateFields(document.RootElement);
        PageStudyDataDto value = JsonSerializer.Deserialize<PageStudyDataDto>(json, JsonOptions)
            ?? throw new JsonException("Study metadata must be an object.");
        Validate(value);
        return value;
    }

    /// <summary>Serializes validated metadata deterministically; the empty state is always an empty object.</summary>
    public static string Serialize(PageStudyDataDto value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Validate(value);
        if (value.Progress == new StudyProgressDto() && value.Sources.Count == 0)
        {
            return "{}";
        }
        string json = JsonSerializer.Serialize(value, JsonOptions);
        ValidateEnvelope(json);
        return json;
    }

    /// <summary>Normalizes supported metadata without changing the order of references.</summary>
    public static string Canonicalize(string json) => Serialize(Deserialize(json));

    /// <summary>Recognizes an empty supported document; unknown formats are conservatively nonempty.</summary>
    public static bool IsEmpty(string json)
    {
        try
        {
            return Canonicalize(json) == "{}";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Validates an optional URL without resolving DNS or accessing the resource.</summary>
    public static bool IsSafeSourceUrl(string url) => url is not null && (url.Length == 0
        || (url.Length <= 2048 && !url.Any(char.IsWhiteSpace) && !url.Any(char.IsControl)
            && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 && uri.Host.Length != 0));

    private static JsonDocument ParseEnvelope(string json)
    {
        if (json is null || Encoding.UTF8.GetByteCount(json) > MaximumUtf8Bytes)
        {
            throw new JsonException("Study metadata exceeds the supported size.");
        }
        JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaximumDepth });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();
            throw new JsonException("Study metadata must be an object.");
        }
        return document;
    }

    private static void Validate(PageStudyDataDto value)
    {
        if (value.FormatVersion != 1 || value.Progress is null || value.Sources is null)
        {
            throw new JsonException("The study metadata format is not supported.");
        }
        StudyProgressDto progress = value.Progress;
        if (progress.Status is not ("not_started" or "in_progress" or "to_review" or "completed")
            || progress.Percent is < 0 or > 100
            || (progress.Status == "not_started" && progress.Percent != 0)
            || (progress.Status == "completed" && progress.Percent != 100))
        {
            throw new JsonException("Study progress is invalid.");
        }
        if (value.Sources.Count > MaximumSources)
        {
            throw new JsonException("The reference count exceeds the supported limit.");
        }
        HashSet<Guid> identities = [];
        foreach (PageSourceDto source in value.Sources)
        {
            if (source is null || source.Id == Guid.Empty || !identities.Add(source.Id)
                || source.Kind is not ("web" or "book" or "article" or "video" or "lecture" or "other")
                || !ValidText(source.Title, 300) || string.IsNullOrWhiteSpace(source.Title)
                || !ValidText(source.Authors, 500) || !ValidText(source.Publisher, 300)
                || source.PublicationYear is < 1 or > 9999 || !IsSafeSourceUrl(source.Url)
                || !ValidText(source.Doi, 256) || !ValidText(source.Pages, 100) || !ValidText(source.Notes, 2000))
            {
                throw new JsonException("A page reference is invalid.");
            }
        }
    }

    private static bool ValidText(string value, int maximumLength) => value is not null
        && value.Length <= maximumLength && !value.Any(character => char.IsControl(character) && character is not ('\n' or '\r' or '\t'));

    private static void RejectDuplicateFields(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException("Study metadata contains a repeated field.");
                }
                RejectDuplicateFields(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                RejectDuplicateFields(item);
            }
        }
    }
}
