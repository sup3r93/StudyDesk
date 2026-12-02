namespace StudyDesk.Desktop.Study;

/// <summary>Reserves one native image operation through its asynchronous evaluation and durable save.</summary>
internal sealed class ImageInsertionGate
{
    /// <summary>Indicates that the accepted operation still owns the native busy reservation.</summary>
    internal bool IsReserved { get; private set; }

    /// <summary>Acquires before any modal or await and always releases after the complete operation or failure.</summary>
    internal async Task RunAsync(Func<bool> canStart, Action<bool> setBusy, Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(canStart);
        ArgumentNullException.ThrowIfNull(setBusy);
        ArgumentNullException.ThrowIfNull(operation);
        if (IsReserved || !canStart())
        {
            return;
        }

        IsReserved = true;
        try
        {
            setBusy(true);
            await operation();
        }
        finally
        {
            IsReserved = false;
            setBusy(false);
        }
    }
}
