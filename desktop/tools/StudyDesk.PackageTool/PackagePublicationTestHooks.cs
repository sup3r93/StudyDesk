namespace StudyDesk.PackageTool;

/// <summary>Exposes one deterministic publication boundary to the friend test assembly without a public bypass or shared parallel-test state.</summary>
internal static class PackagePublicationTestHooks
{
    private static readonly AsyncLocal<Action<string>?> BeforeMoveCallback = new();

    internal static Action<string>? BeforeMove
    {
        get => BeforeMoveCallback.Value;
        set => BeforeMoveCallback.Value = value;
    }

    internal static void AtBeforeMove(string stagedPath) => BeforeMoveCallback.Value?.Invoke(stagedPath);
}
