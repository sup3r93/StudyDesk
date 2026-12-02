using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace StudyDesk.PackageTool.Tests;

/// <summary>Checks the strict publication-only CLI and executes the real producer only against an ephemeral inert fixture.</summary>
public sealed class PackageCommandTests
{
    /// <summary>Missing, repeated, relative, unknown and private-key CLI arguments are never accepted.</summary>
    [Theory]
    [InlineData()]
    [InlineData("--source", "relative", "--output", "C:\\release.zip", "--approved-manifest-sha256", "abcd")]
    [InlineData("--private-key", "C:\\never-log-private.pem")]
    [InlineData("--source", "C:\\source", "--source", "C:\\second")]
    [InlineData("--apply")]
    [InlineData("--source")]
    public void UnsafeOrAmbiguousArgumentsAreRejected(params string[] arguments)
    {
        Assert.Throws<PackageBuildException>(() => PackageArguments.Parse(arguments));
    }

    /// <summary>Preserves the external approval pin and only public path inputs in the parsed request.</summary>
    [Fact]
    public void CompleteArgumentsParseWithoutAnySigningKeyInput()
    {
        PackageBuildRequest request = PackageArguments.Parse(["--source", "C:\\Approved package", "--approved-manifest-sha256", new string('a', 64),
            "--output", "C:\\Output\\release.zip", "--public-key-output", "C:\\Output\\public.pem"]);
        Assert.Equal(new string('A', 64), request.ApprovedManifestSha256);
        Assert.Equal("C:\\Output\\public.pem", request.PublicKeyOutputPath);
    }

    /// <summary>CLI success uses the private-key path only in the child process environment and emits public JSON without private details.</summary>
    [Fact]
    public async Task RealCliBuildsApprovedEphemeralFixtureWithoutLoggingPrivateKey()
    {
        using PackageFixture fixture = new();
        string[] arguments = ["--source", fixture.Source, "--approved-manifest-sha256", fixture.Approval,
            "--output", fixture.OutputPath, "--public-key-output", fixture.PublicOutputPath];
        (int code, string output, string error) = await RunProducer(arguments, fixture.PrivateKeyPath);
        Assert.Equal(0, code);
        Assert.Equal(string.Empty, error);
        Assert.DoesNotContain(fixture.PrivateKeyPath, output, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", output, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(output);
        Assert.True(document.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(fixture.Fingerprint, document.RootElement.GetProperty("result").GetProperty("publicKeyFingerprint").GetString());
        Assert.Equal(fixture.Version, document.RootElement.GetProperty("result").GetProperty("targetVersion").GetString());
        Assert.True(File.Exists(fixture.OutputPath));
    }

    /// <summary>Even an unreadable missing key is never diagnosed before a wrong external approval digest is rejected.</summary>
    [Fact]
    public async Task CliApprovalMismatchPrecedesKeyAccessAndRedactsAllKeyDetails()
    {
        using PackageFixture fixture = new();
        string privatePath = Path.Combine(fixture.TrustDirectory, "missing-sensitive-key.pem");
        (int code, string output, string error) = await RunProducer(["--source", fixture.Source, "--approved-manifest-sha256", new string('0', 64),
            "--output", fixture.OutputPath], privatePath);
        Assert.Equal(2, code);
        Assert.Equal(string.Empty, error);
        Assert.DoesNotContain(privatePath, output, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(output);
        Assert.Equal("approval_mismatch", document.RootElement.GetProperty("error").GetString());
        Assert.False(File.Exists(fixture.OutputPath));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.OutputDirectory));
    }

    private static async Task<(int Code, string Output, string Error)> RunProducer(string[] arguments, string privateKeyPath)
    {
        string testAssembly = typeof(PackageCommandTests).Assembly.Location;
        string producerAssembly = typeof(PackageBuilder).Assembly.Location;
        ProcessStartInfo start = new("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add("--runtimeconfig");
        start.ArgumentList.Add(Path.ChangeExtension(testAssembly, ".runtimeconfig.json"));
        start.ArgumentList.Add("--depsfile");
        start.ArgumentList.Add(Path.ChangeExtension(testAssembly, ".deps.json"));
        start.ArgumentList.Add(producerAssembly);
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        start.Environment[PackageBuilder.SigningKeyEnvironmentVariable] = privateKeyPath;
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("The test producer did not start.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        return (process.ExitCode, await output, await error);
    }
}
