namespace StudyDesk.Desktop.Export;

/// <summary>Keeps warning review and lifecycle checks ahead of destination selection and any file creation.</summary>
internal static class DocumentExportSaveSequence
{
    /// <summary>Returns false only before a write starts; a write failure propagates and can never become a success result.</summary>
    internal static async Task<bool> WriteApprovedAsync(Func<bool> canContinue, Func<bool> reviewWarnings,
        Func<string?> chooseDestination, Func<string, Task> writeNew)
    {
        if (!canContinue() || !reviewWarnings() || !canContinue()) { return false; }
        string? destination = chooseDestination();
        if (destination is null || !canContinue()) { return false; }
        await writeNew(destination);
        return true;
    }
}
