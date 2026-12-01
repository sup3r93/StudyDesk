using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StudyDesk.PackageTool;

/// <summary>Provides the build-only release CLI; it never installs, applies an update or executes packaged binaries.</summary>
public static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    /// <summary>Emits only public publication metadata or generic coded errors; private-key inputs remain process-local.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The CLI must fail closed without exposing sensitive signing-key paths in unexpected exception output.")]
    public static int Main(string[] args)
    {
        using CancellationTokenSource cancellation = new();
        ConsoleCancelEventHandler cancel = (_, eventArgs) => { eventArgs.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            PackageBuildRequest request = PackageArguments.Parse(args);
            PackageBuildResult result = PackageBuilder.Build(request, cancellationToken: cancellation.Token);
            Console.WriteLine(JsonSerializer.Serialize(new { success = true, result }, JsonOptions));
            return 0;
        }
        catch (OperationCanceledException)
        {
            WriteError("cancelled");
            return 3;
        }
        catch (PackageBuildException error)
        {
            WriteError(error.Code);
            return 2;
        }
        catch (Exception)
        {
            WriteError("build_failed");
            return 2;
        }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static void WriteError(string code) => Console.WriteLine(JsonSerializer.Serialize(new { success = false, error = code }, JsonOptions));
}
