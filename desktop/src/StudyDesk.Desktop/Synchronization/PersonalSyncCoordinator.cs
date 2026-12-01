namespace StudyDesk.Desktop.Synchronization;

/// <summary>Owns one awaited personal cycle and drains its real work before native modal, close or binding transitions.</summary>
internal sealed class PersonalSyncCoordinator : IAsyncDisposable
{
    private readonly object stateLock = new();
    private ActiveRun? active;
    private int pauseCount;
    private bool stopping;

    internal bool IsRunning { get { lock (stateLock) { return active is not null; } } }
    internal bool IsPaused { get { lock (stateLock) { return pauseCount != 0; } } }
    internal bool IsStopping { get { lock (stateLock) { return stopping; } } }

    /// <summary>Reserves before returning; a rejected cycle performs no caller work and starts no detached task.</summary>
    internal Task<bool> TryRunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        cancellationToken.ThrowIfCancellationRequested();
        ActiveRun run;
        lock (stateLock)
        {
            if (stopping || pauseCount != 0 || active is not null) { return Task.FromResult(false); }
            run = new ActiveRun(CancellationTokenSource.CreateLinkedTokenSource(cancellationToken));
            active = run;
        }
        return ExecuteAsync(operation, run);
    }

    /// <summary>Blocks new work synchronously, requests cancellation, then awaits the original cycle even if cancellation is ignored.</summary>
    internal async Task<IDisposable> PauseAsync()
    {
        ActiveRun? run;
        bool startCancellation;
        lock (stateLock)
        {
            pauseCount = checked(pauseCount + 1);
            (run, startCancellation) = PrepareCancellationLocked();
        }
        try
        {
            await CancelAndDrainAsync(run, startCancellation).ConfigureAwait(false);
            return new PauseLease(this);
        }
        catch
        {
            ReleasePause();
            throw;
        }
    }

    /// <summary>Requests cancellation without acknowledging receipts, removing queue entries or disposing resources beneath the cycle.</summary>
    internal Task CancelAsync()
    {
        ActiveRun? run;
        bool startCancellation;
        lock (stateLock) { (run, startCancellation) = PrepareCancellationLocked(); }
        return CancelAndDrainAsync(run, startCancellation);
    }

    /// <summary>Permanently refuses new work before draining; repeated close requests await the same original cycle.</summary>
    internal Task StopAsync()
    {
        ActiveRun? run;
        bool startCancellation;
        lock (stateLock) { stopping = true; (run, startCancellation) = PrepareCancellationLocked(); }
        return CancelAndDrainAsync(run, startCancellation);
    }

    /// <summary>Completes synchronous host disposal only after its asynchronous close barrier has drained the cycle.</summary>
    internal void CompleteIdleShutdown()
    {
        lock (stateLock)
        {
            if (active is not null) { throw new InvalidOperationException("Personal synchronization must be drained before host disposal."); }
            stopping = true;
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task<bool> ExecuteAsync(Func<CancellationToken, Task> operation, ActiveRun run)
    {
        try
        {
            await operation(run.Cancellation.Token).ConfigureAwait(false);
            return true;
        }
        finally
        {
            lock (stateLock) { run.OperationFinished = true; }
            FinalizeIfReady(run);
            // Do not await cancellation here: a registered callback may legitimately wait for this original operation task.
        }
    }

    private (ActiveRun? Run, bool Start) PrepareCancellationLocked()
    {
        ActiveRun? run = active;
        bool start = run is not null && !run.OperationFinished && !run.CancellationStarted;
        if (start) { run!.CancellationStarted = true; }
        return (run, start);
    }

    private async Task CancelAndDrainAsync(ActiveRun? run, bool startCancellation)
    {
        if (run is null) { return; }
        try
        {
            if (startCancellation)
            {
                try { await run.Cancellation.CancelAsync().ConfigureAwait(false); }
                catch (Exception error) when (error is AggregateException or ObjectDisposedException) { run.CancellationFailed = true; }
                finally
                {
                    lock (stateLock) { run.CancellationFinished = true; }
                    FinalizeIfReady(run);
                }
            }
        }
        finally
        {
            // This lifetime includes both the original operation and its cancellation callbacks, even for repeated Close/Pause calls.
            await run.Drained.Task.ConfigureAwait(false);
        }
        if (run.CancellationFailed) { throw new InvalidOperationException("Personal synchronization cancellation could not complete normally."); }
    }

    private void FinalizeIfReady(ActiveRun run)
    {
        lock (stateLock)
        {
            if (run.Finalizing || !run.OperationFinished || (run.CancellationStarted && !run.CancellationFinished)) { return; }
            run.Finalizing = true;
        }
        // Keep ownership and prevent a new cycle until disposal is complete; never dispose a CTS while CancelAsync still owns callbacks.
        run.Cancellation.Dispose();
        lock (stateLock)
        {
            if (ReferenceEquals(active, run)) { active = null; }
            run.Drained.TrySetResult();
        }
    }

    private void ReleasePause()
    {
        lock (stateLock)
        {
            if (pauseCount <= 0) { throw new InvalidOperationException("The personal synchronization pause is not active."); }
            pauseCount--;
        }
    }

    private sealed class ActiveRun(CancellationTokenSource cancellation)
    {
        internal CancellationTokenSource Cancellation { get; } = cancellation;
        internal bool OperationFinished { get; set; }
        internal bool CancellationStarted { get; set; }
        internal bool CancellationFinished { get; set; }
        internal bool CancellationFailed { get; set; }
        internal bool Finalizing { get; set; }
        internal TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class PauseLease(PersonalSyncCoordinator owner) : IDisposable
    {
        private PersonalSyncCoordinator? coordinator = owner;
        public void Dispose() => Interlocked.Exchange(ref coordinator, null)?.ReleasePause();
    }
}
