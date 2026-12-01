namespace StudyDesk.Desktop.Study;

/// <summary>Reports slow image evaluation without treating an unresolved renderer operation as a failed insertion.</summary>
internal static class ImageEvaluationAwaiter
{
    /// <summary>Shows a pending indication after the threshold while still awaiting the original evaluation task.</summary>
    internal static async Task<T> AwaitAsync<T>(Task<T> evaluation, TimeSpan threshold, Action onPending)
    {
        using CancellationTokenSource delay = new();
        try
        {
            return await AwaitAsync(evaluation, Task.Delay(threshold, delay.Token), onPending);
        }
        finally
        {
            // A fast evaluation no longer needs its pending-indication timer.
            delay.Cancel();
        }
    }

    /// <summary>Uses a controllable threshold signal for deterministic nonvisual checks of the same waiting behavior.</summary>
    internal static async Task<T> AwaitAsync<T>(Task<T> evaluation, Task threshold, Action onPending)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        ArgumentNullException.ThrowIfNull(threshold);
        ArgumentNullException.ThrowIfNull(onPending);
        Task completed = await Task.WhenAny(evaluation, threshold);
        if (completed != evaluation && !evaluation.IsCompleted)
        {
            onPending();
        }
        // Neither a slow response nor the status indication can cancel or replace the original native task.
        return await evaluation;
    }
}
