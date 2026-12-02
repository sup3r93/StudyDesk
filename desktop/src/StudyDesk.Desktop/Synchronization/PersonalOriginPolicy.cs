namespace StudyDesk.Desktop.Synchronization;

/// <summary>Uses the store's canonical authority spelling without rewriting any persisted association or frozen operation.</summary>
internal static class PersonalOriginPolicy
{
    internal static string Canonical(Uri configuredOrigin)
    {
        ArgumentNullException.ThrowIfNull(configuredOrigin);
        return configuredOrigin.GetLeftPart(UriPartial.Authority);
    }

    internal static bool Matches(string boundOrigin, Uri configuredOrigin) =>
        string.Equals(boundOrigin, Canonical(configuredOrigin), StringComparison.Ordinal);
}
