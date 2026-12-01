namespace StudyDesk.Desktop.Synchronization;

/// <summary>Requires durable evidence for a synchronized label and keeps local persistence separate from transport results.</summary>
internal static class PersonalSyncStatusPolicy
{
    /// <summary>Keeps earlier transport or association feedback while a failed local operation invalidates the displayed status.</summary>
    internal static void RequireRefresh(ref string? notice, ref string? retainedNotice)
    {
        if (notice != "personalSync.needsRefresh") { retainedNotice = notice; }
        notice = "personalSync.needsRefresh";
    }

    /// <summary>Clears only this uncertainty after a complete read, preserving any independently published notice.</summary>
    internal static void CompleteRead(ref string? notice, ref string? retainedNotice)
    {
        if (notice == "personalSync.needsRefresh") { notice = retainedNotice; }
        retainedNotice = null;
    }

    internal static string Select(string? state, int pending, int frozen, int issues, int pendingHistory, bool running, string? notice)
    {
        if (pending < 0 || frozen < 0 || issues < 0 || pendingHistory < 0) { throw new ArgumentOutOfRangeException(nameof(pending)); }
        if (notice == "personalSync.needsRefresh") { return "personalSync.needsRefresh"; }
        if (running) { return "personalSync.running"; }
        if (state == "suspended" || notice == "personalSync.associationChanged") { return "personalSync.associationChanged"; }
        if (notice is "personalSync.choicePending" or "personalSync.pending") { return "personalSync.pending"; }
        if (issues > 0 || state == "conflict") { return "personalSync.conflict"; }
        if (pending > 0 || frozen > 0 || pendingHistory > 0 || state == "pending") { return "personalSync.pending"; }
        if (notice is not null) { return "personalSync.savedLocally"; }
        return state == "synchronized" ? "personalSync.synchronized" : "personalSync.localOnly";
    }
}
