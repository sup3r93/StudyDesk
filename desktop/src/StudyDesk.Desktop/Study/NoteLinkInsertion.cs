namespace StudyDesk.Desktop.Study;

/// <summary>Completes the accepted native insertion inside its owner's existing busy reservation.</summary>
internal static class NoteLinkInsertion
{
    /// <summary>Rechecks the original editable context and awaits the actual renderer, save and graph refresh in order.</summary>
    internal static async Task RunAsync(Func<bool> canInsert, Func<Task> enableEditing, Func<Task<bool>> evaluate,
        Func<Task> save, Func<Task> refreshGraph)
    {
        ArgumentNullException.ThrowIfNull(canInsert);
        ArgumentNullException.ThrowIfNull(enableEditing);
        ArgumentNullException.ThrowIfNull(evaluate);
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(refreshGraph);
        if (!canInsert())
        {
            return;
        }

        await enableEditing();
        if (!canInsert())
        {
            return;
        }

        if (!await evaluate())
        {
            throw new InvalidOperationException("The internal link was not inserted into the current note.");
        }
        if (!canInsert())
        {
            return;
        }

        await save();
        if (canInsert())
        {
            await refreshGraph();
        }
    }
}
