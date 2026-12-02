namespace StudyDesk.Desktop.Synchronization;

/// <summary>Owns the workspace pairing reservation across its asynchronous drain and complete modal lifetime.</summary>
internal static class ServerPairingEntryPolicy
{
    /// <summary>Reserves synchronously, rejects a stale lifecycle after draining, and always releases the pause before the reservation.</summary>
    internal static async Task<bool> RunAsync(Func<bool> tryReserve, Func<Task<IDisposable>> pause,
        Func<bool> canContinue, Func<Task> open, Action release)
    {
        if (!tryReserve()) { return false; }
        IDisposable? lease = null;
        try
        {
            lease = await pause();
            if (!canContinue()) { return false; }
            await open();
            return true;
        }
        finally
        {
            try { lease?.Dispose(); }
            finally { release(); }
        }
    }
}
