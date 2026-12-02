namespace StudyDesk.Desktop.Personal;

/// <summary>Reserves one independent personal action before awaiting existing work; it never captures or saves a note or changes renderer mode.</summary>
internal static class PersonalCommandEntrySequence
{
    /// <summary>Retains the note-safe entry route when leaving another surface, and isolates switches between personal sections.</summary>
    internal static Task NavigateAsync(bool alreadyPersonal, Func<Task> retainedNoteRoute, Func<Task> personalSectionRoute)
    {
        ArgumentNullException.ThrowIfNull(retainedNoteRoute);
        ArgumentNullException.ThrowIfNull(personalSectionRoute);
        return alreadyPersonal ? personalSectionRoute() : retainedNoteRoute();
    }

    /// <summary>Reports only the personal failure key; callers supply no note-feedback or renderer callback to this path.</summary>
    internal static async Task HandleFailureAsync(Func<Task> operation, Func<Exception, bool> isExpected, Action<string> reportPersonalFailure)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(isExpected);
        ArgumentNullException.ThrowIfNull(reportPersonalFailure);
        try { await operation(); }
        catch (Exception error) when (isExpected(error)) { reportPersonalFailure("personal.operationFailed"); }
    }
    /// <summary>Drains synchronization and prior note writes, then restores prior scheduling before releasing every reservation.</summary>
    internal static async Task<bool> RunAsync(Func<bool> canReserve, Action reserve, Func<Task<IDisposable>> pause,
        Func<Task> drainPriorNoteSave, Func<bool> isCurrent, Func<Task> action, Action restore, Action release, Action? onFailure = null)
    {
        ArgumentNullException.ThrowIfNull(canReserve);
        ArgumentNullException.ThrowIfNull(reserve);
        ArgumentNullException.ThrowIfNull(pause);
        ArgumentNullException.ThrowIfNull(drainPriorNoteSave);
        ArgumentNullException.ThrowIfNull(isCurrent);
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(restore);
        ArgumentNullException.ThrowIfNull(release);
        if (!canReserve()) { return false; }
        IDisposable? ownedPause = null;
        bool failureReported = false;
        void ReportFailure()
        {
            if (failureReported) { return; }
            failureReported = true;
            onFailure?.Invoke();
        }
        void RunCleanup(Action cleanup)
        {
            try { cleanup(); }
            catch { ReportFailure(); throw; }
        }
        try
        {
            reserve();
            ownedPause = await pause();
            await drainPriorNoteSave();
            if (!isCurrent()) { return false; }
            await action();
            return true;
        }
        catch
        {
            ReportFailure();
            throw;
        }
        finally
        {
            try { RunCleanup(restore); }
            finally
            {
                try { RunCleanup(() => ownedPause?.Dispose()); }
                finally { release(); }
            }
        }
    }
}
