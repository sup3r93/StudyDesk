namespace StudyDesk.PackageTool;

/// <summary>Parses only explicit publication paths and the independent source approval digest.</summary>
public static class PackageArguments
{
    /// <summary>Rejects duplicate, missing, relative and unknown options; signing keys can never arrive on the command line.</summary>
    public static PackageBuildRequest Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        for (int index = 0; index < arguments.Count; index++)
        {
            string option = arguments[index];
            if (option is not ("--source" or "--approved-manifest-sha256" or "--output" or "--public-key-output")
                || ++index >= arguments.Count || arguments[index].StartsWith("--", StringComparison.Ordinal)
                || !values.TryAdd(option, arguments[index]))
            {
                throw new PackageBuildException("arguments_invalid");
            }
        }
        if (!values.TryGetValue("--source", out string? source) || !values.TryGetValue("--approved-manifest-sha256", out string? approval)
            || !values.TryGetValue("--output", out string? output) || approval.Length != 64 || !approval.All(char.IsAsciiHexDigit))
        {
            throw new PackageBuildException("arguments_invalid");
        }
        string? publicOutput = values.GetValueOrDefault("--public-key-output");
        return new PackageBuildRequest(PackageBuilder.AbsoluteLocalPath(source, file: false), approval.ToUpperInvariant(),
            PackageBuilder.AbsoluteLocalPath(output, file: true), publicOutput is null ? null : PackageBuilder.AbsoluteLocalPath(publicOutput, file: true));
    }
}
