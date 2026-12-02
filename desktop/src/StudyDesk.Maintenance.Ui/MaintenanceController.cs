using System.Security.Cryptography;
using System.Text.Json;
using StudyDesk.Launcher;
using StudyDesk.Maintenance;

namespace StudyDesk.Maintenance.Ui;

/// <summary>Coordinates preview, independent fingerprint acknowledgement and explicit confirmation without performing file operations itself.</summary>
public sealed class MaintenanceController : IDisposable
{
    private PreparedMaintenancePlan? prepared;
    private MaintenanceInput? reviewedInput;
    private CancellationTokenSource? operation;
    private string statusKey = "status.ready";
    private object?[] statusArguments = [];
    private bool disposed;

    /// <summary>Creates an owner-local frontend without inspecting credentials or desktop data.</summary>
    public MaintenanceController(MaintenanceTool tool, MaintenanceInput input, MaintenanceStrings strings)
    {
        Tool = tool;
        Input = input ?? throw new ArgumentNullException(nameof(input));
        Strings = strings ?? throw new ArgumentNullException(nameof(strings));
    }

    /// <summary>Signals presentation changes on the caller's UI context.</summary>
    public event EventHandler? Changed;
    /// <summary>Gets the fixed operation type.</summary>
    public MaintenanceTool Tool { get; }
    /// <summary>Gets dedicated localized text and formatting.</summary>
    public MaintenanceStrings Strings { get; }
    /// <summary>Gets current public path/pin inputs.</summary>
    public MaintenanceInput Input { get; private set; }
    /// <summary>Gets the exact current verified preview, if one exists.</summary>
    public MaintenancePreview? Preview => prepared?.Preview;
    /// <summary>Gets whether the user has acknowledged this exact preview and its independent fingerprint.</summary>
    public bool ReviewAcknowledged { get; private set; }
    /// <summary>Gets whether an asynchronous validation, application or explicit recovery is active.</summary>
    public bool IsBusy => operation is not null;
    /// <summary>Gets whether cancellation can still be requested for the current phase.</summary>
    public bool CanCancel => operation is { IsCancellationRequested: false };
    /// <summary>Gets whether the current frozen Core plan may be offered for explicit application.</summary>
    public bool CanApply => !disposed && !IsBusy && prepared is not null && ReviewAcknowledged && Input == reviewedInput;
    /// <summary>Gets an honest localized stage or actual result, without fabricated percentage progress.</summary>
    public string Status => Strings.Format(statusKey, statusArguments);
    /// <summary>Gets actual remaining paths returned by Core after removal.</summary>
    public IReadOnlyList<string> RemainingFiles { get; private set; } = [];
    /// <summary>Gets whether the last result requires recovery or conservative manual review.</summary>
    public bool RecoveryRequired { get; private set; }

    /// <summary>Invalidates approval on any input change; an old plan cannot be reused for another root, bundle, key or fingerprint.</summary>
    public void ChangeInput(MaintenanceInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (disposed || IsBusy || input == Input) { return; }
        Input = input;
        InvalidatePreview();
        SetStatus("status.changed");
    }

    /// <summary>Acknowledges only an already verified preview, never an unverified form.</summary>
    public void AcknowledgeReview(bool acknowledged)
    {
        ReviewAcknowledged = !disposed && !IsBusy && prepared is not null && acknowledged;
        Notify();
    }

    /// <summary>Builds a read-only Core plan off the UI thread; no apply method is invoked.</summary>
    public async Task VerifyAsync()
    {
        if (disposed || IsBusy) { return; }
        InvalidatePreview();
        MaintenanceInput captured = Input;
        await RunAsync("status.verifying", mayMutate: false, async cancellationToken =>
        {
            PreparedMaintenancePlan next = await Task.Run(() => PreparedMaintenancePlan.Create(Tool, captured, cancellationToken), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (Input != captured) { return; }
            prepared = next;
            reviewedInput = captured;
            RecoveryRequired = false;
            SetStatus("status.preview");
        });
    }

    /// <summary>Requires a second explicit modal confirmation tied to the exact currently acknowledged preview.</summary>
    public async Task ApplyAsync(Func<MaintenancePreview, bool> confirm)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        if (!CanApply) { return; }
        PreparedMaintenancePlan target = prepared!;
        if (!confirm(target.Preview) || !CanApply || !ReferenceEquals(prepared, target)) { return; }
        ReviewAcknowledged = false;
        await RunAsync("status.applying", mayMutate: true, async cancellationToken =>
        {
            if (target.Update is UpdatePlan update)
            {
                UpdateResult result = await Task.Run(() => update.ApplyAsync(cancellationToken), cancellationToken);
                RecordUpdateResult(result);

            }
            else if (target.Uninstall is UninstallPlan uninstall)
            {
                UninstallResult result = await Task.Run(() => uninstall.ApplyAsync(cancellationToken), cancellationToken);
                RecoveryRequired = result.RecoveryRequired;
                RemainingFiles = result.RemainingFiles.ToArray();
                SetStatus(result.CancellationRequested ? "status.uninstallCancelled" : "status.uninstalled", result.DeletedFiles, result.RemainingFiles.Count);
            }
            InvalidatePreview(clearResult: false);
        });
    }

    /// <summary>Reports activation and outstanding recovery separately, preserving the actual Core outcome in the main status and warning.</summary>
    internal void RecordUpdateResult(UpdateResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        RecoveryRequired = result.RecoveryRequired;
        if (result.Committed)
        {
            SetStatus(result.RecoveryRequired ? "status.updateCommittedRecovery" : "status.updateCommitted",
                result.ActiveVersion, result.FilesWritten, result.BytesWritten);
        }
        else { SetStatus("status.updateNotCommitted", result.ActiveVersion); }
    }
    /// <summary>Runs only the user's explicit recovery request; every recovery invalidates previous preview approval.</summary>
    public async Task RecoverAsync()
    {
        if (disposed || IsBusy) { return; }
        InvalidatePreview();
        await RunAsync("status.recovering", mayMutate: true, async cancellationToken =>
        {
            string root = MaintenanceArguments.RequireAbsolutePath(Input.Root);
            RecoveryResult result = await Task.Run(() => MaintenanceRecovery.RecoverAsync(root, cancellationToken), cancellationToken);
            RecoveryRequired = result.HasPendingWork;
            string key = result.Outcome switch
            {
                RecoveryOutcome.None => "recovery.none",
                RecoveryOutcome.UpdateRolledBackBeforeCommit => "recovery.rollback",
                RecoveryOutcome.UpdateCompletedAfterCommit => "recovery.completed",
                RecoveryOutcome.UninstallPending => "recovery.uninstall",
                _ => "recovery.manual",
            };
            SetStatus(key);
        });
    }

    /// <summary>Requests cancellation but leaves completion and commit reporting exclusively to Core.</summary>
    public void RequestCancellation()
    {
        if (operation is null || operation.IsCancellationRequested) { return; }
        operation.Cancel();
        SetStatus("status.cancelRequested");
    }

    /// <summary>Releases the cancellation source only after the window has safely waited for an active operation.</summary>
    public void Dispose()
    {
        if (disposed) { return; }
        disposed = true;
        operation?.Cancel();
        operation?.Dispose();
        operation = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>Owns one cancellation lifetime and distinguishes planning failure from potentially partial application.</summary>
    private async Task RunAsync(string stage, bool mayMutate, Func<CancellationToken, Task> action)
    {
        using CancellationTokenSource cancellation = new();
        operation = cancellation;
        SetStatus(stage);
        try { await action(cancellation.Token); }
        catch (OperationCanceledException)
        {
            InvalidatePreview(clearResult: false);
            RecoveryRequired = mayMutate;
            SetStatus(mayMutate ? "status.recoveryNeeded" : "status.cancelled");
        }
        catch (Exception error) when (IsExpected(error))
        {
            InvalidatePreview(clearResult: false);
            RecoveryRequired = mayMutate || error is MaintenanceException { Code: "recovery_required" };
            string key = error switch
            {
                InstallationBusyException => "error.busy",
                MaintenanceException coded when Strings.Translations.ContainsKey("error." + coded.Code) => "error." + coded.Code,
                _ => mayMutate ? "error.generic" : "error.validation",
            };
            SetStatus(key);
        }
        finally { operation = null; Notify(); }
    }

    /// <summary>Drops all apply authority while optionally retaining the actual result list for review.</summary>
    private void InvalidatePreview(bool clearResult = true)
    {
        prepared = null;
        reviewedInput = null;
        ReviewAcknowledged = false;
        if (clearResult) { RemainingFiles = []; }
    }

    /// <summary>Changes a localized status without exposing raw exceptions or file contents.</summary>
    private void SetStatus(string key, params object?[] values) { statusKey = key; statusArguments = values; Notify(); }
    /// <summary>Notifies the current owner window without creating a WPF object.</summary>
    private void Notify() => Changed?.Invoke(this, EventArgs.Empty);
    /// <summary>Recognizes expected Core, filesystem and cryptographic validation failures.</summary>
    internal static bool IsExpected(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
        or InvalidOperationException or CryptographicException or JsonException;
}
