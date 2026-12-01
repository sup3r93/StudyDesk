namespace StudyDesk.Server.Personal;

/// <summary>Controls rollout without enabling personal synchronization implicitly on an existing centre.</summary>
public sealed record PersonalSyncServerOptions(bool Enabled)
{
    /// <summary>Reads the explicit rollout flag; absence keeps all personal capabilities disabled.</summary>
    public static PersonalSyncServerOptions FromEnvironment()
    {
        string? value = Environment.GetEnvironmentVariable("STUDYDESK_SERVER_PERSONAL_SYNC_ENABLED");
        if (value is not null && !bool.TryParse(value, out _))
        { throw new InvalidOperationException("STUDYDESK_SERVER_PERSONAL_SYNC_ENABLED must be true or false."); }
        return new(string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Reports a content-free protocol refusal without leaking private storage diagnostics.</summary>
public sealed class PersonalProtocolException(string code, int statusCode = 409) : Exception("The personal operation was refused.")
{
    /// <summary>Gets the stable machine-readable refusal.</summary>
    public string Code { get; } = code;
    /// <summary>Gets the appropriate HTTP status.</summary>
    public int StatusCode { get; } = statusCode;
}
