using System.Text;
using StudyDesk.Backup;
using StudyDesk.Desktop.Recovery;

namespace StudyDesk.Desktop.Backup;

/// <summary>Packs exact inert editor captures and gates ordinary saves while native backup owns its reservation.</summary>
internal static class BackupDraftCapturePolicy
{
    private const string EmptyJson = "{\"formatVersion\":1,\"drafts\":[]}";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Distinguishes an explicitly empty capture from an unavailable capture without initializing storage.</summary>
    internal static BackupDraftCapture Capture(EditorDraftRecoveryData? draft, DateTimeOffset capturedAt) =>
        BackupDraftCapture.FromJson(CreateJson(draft, capturedAt));

    /// <summary>Embeds the bounded recovery object directly, preserving raw fields and excluding transient bridge state.</summary>
    internal static string CreateJson(EditorDraftRecoveryData? draft, DateTimeOffset capturedAt)
    {
        if (draft is null) { return EmptyJson; }
        byte[] bytes = EditorDraftRecoveryEnvelope.Serialize(draft, capturedAt);
        return "{\"formatVersion\":1,\"drafts\":[" + StrictUtf8.GetString(bytes) + "]}";
    }

    /// <summary>Blocks both new saves and a waiter queued before backup reserved the native draft.</summary>
    internal static async Task WaitForSaveAsync(SemaphoreSlim gate, Func<bool> isReserved)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(isReserved);
        ThrowIfReserved(isReserved());
        await gate.WaitAsync();
        try { ThrowIfReserved(isReserved()); }
        catch { gate.Release(); throw; }
    }

    private static void ThrowIfReserved(bool reserved)
    {
        if (reserved) { throw new OperationCanceledException("Backup currently reserves the native editor draft."); }
    }

    /// <summary>Rejects an earlier page/session after any awaited capture or worker step.</summary>
    internal static bool IsSelectionCurrent(Guid? expectedPage, string expectedSession, Guid? page, string session) =>
        expectedPage == page && string.Equals(expectedSession, session, StringComparison.Ordinal);

    /// <summary>Never restarts an already paused autosave timer or a conflicted, closing or unavailable editor.</summary>
    internal static bool ShouldResumeAutosave(bool wasEnabled, bool editorReady, bool conflicted, bool closing, bool disposed) =>
        wasEnabled && editorReady && !conflicted && !closing && !disposed;
}
