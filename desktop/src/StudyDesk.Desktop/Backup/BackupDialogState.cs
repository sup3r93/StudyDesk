using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using Engine = StudyDesk.Backup;

namespace StudyDesk.Desktop.Backup;

internal enum BackupDialogOperation { None, Create, Verify, Extract }

/// <summary>Contains only actual operation metadata and immutable presentation state, never active-profile instructions.</summary>
internal sealed record BackupDialogReport(string SummaryKey, bool RequiresAttention, string? InputPath, string? OutputPath,
    string? RetainedStagingDirectory, Guid? BackupId = null, Engine.BackupCompleteness? Completeness = null,
    int? FileCount = null, long? TotalBytes = null, IReadOnlyList<Engine.BackupDatabaseCapture>? DatabaseCaptures = null);

/// <summary>Keeps cancellation/close gating and honest publication projection independent of WPF and filesystem operations.</summary>
internal sealed class BackupDialogState(bool captureAvailable)
{
    private bool savedOnlyApproved;
    internal bool IsBusy { get; private set; }
    internal bool CancellationRequested { get; private set; }
    internal bool AwaitingSavedOnlyConfirmation { get; private set; }
    internal BackupDialogOperation Operation { get; private set; }
    internal BackupDialogReport? Report { get; private set; }
    private string? inputPath;
    private string? outputPath;

    internal bool PrepareCreate()
    {
        RequireIdle();
        savedOnlyApproved = false;
        Report = null;
        AwaitingSavedOnlyConfirmation = !captureAvailable;
        return captureAvailable;
    }
    internal void ApproveSavedOnly()
    {
        RequireIdle();
        if (!AwaitingSavedOnlyConfirmation) { throw new InvalidOperationException("Persisted-only creation was not requested."); }
        AwaitingSavedOnlyConfirmation = false;
        savedOnlyApproved = true;
    }
    internal void DismissCreateApproval() { RequireIdle(); AwaitingSavedOnlyConfirmation = false; savedOnlyApproved = false; }

    internal void Begin(BackupDialogOperation operation, string? selectedArchive = null, string? selectedOutput = null)
    {
        RequireIdle();
        if (operation is not (BackupDialogOperation.Create or BackupDialogOperation.Verify or BackupDialogOperation.Extract)
            || AwaitingSavedOnlyConfirmation || (operation == BackupDialogOperation.Create && !captureAvailable && !savedOnlyApproved))
        { throw new InvalidOperationException("The backup operation is not approved to start."); }
        savedOnlyApproved = false;
        Operation = operation;
        inputPath = selectedArchive;
        outputPath = selectedOutput;
        Report = null;
        CancellationRequested = false;
        IsBusy = true;
    }
    internal bool RequestCancel()
    {
        if (!IsBusy) { return false; }
        CancellationRequested = true;
        return true;
    }
    internal bool RequestClose() { if (!IsBusy) { return true; } RequestCancel(); return false; }

    internal void CompleteCreate(Engine.BackupResult result)
    {
        RequireOperation(BackupDialogOperation.Create);
        bool uncertain = result.Uncertain || result.RetainedStagingDirectory is not null;
        Finish(new BackupDialogReport(PublicationKey(result.Published, uncertain, "backup.resultCreated"), !result.Published || uncertain,
            inputPath, result.ArchivePath, result.RetainedStagingDirectory, result.BackupId, result.Completeness));
    }
    internal void CompleteExtraction(Engine.RecoveryExtractionResult result)
    {
        RequireOperation(BackupDialogOperation.Extract);
        bool uncertain = result.Uncertain || result.RetainedStagingDirectory is not null;
        Finish(new BackupDialogReport(PublicationKey(result.Published, uncertain, "backup.resultExtracted"), !result.Published || uncertain,
            inputPath, result.Directory, result.RetainedStagingDirectory, result.BackupId));
    }
    internal void CompleteVerification(Guid backupId, Engine.BackupCompleteness completeness,
        IReadOnlyList<Engine.BackupFile> files, IReadOnlyList<Engine.BackupDatabaseCapture> captures)
    {
        RequireOperation(BackupDialogOperation.Verify);
        Finish(new BackupDialogReport("backup.resultVerified", false, inputPath, null, null, backupId, completeness,
            files.Count, files.Sum(file => file.Length), new ReadOnlyCollection<Engine.BackupDatabaseCapture>(captures.ToArray())));
    }
    internal void Fail(string errorKey, string? retainedStagingDirectory = null)
    {
        if (!IsBusy) { throw new InvalidOperationException("No backup operation is running."); }
        Finish(new BackupDialogReport(errorKey, true, inputPath, outputPath, retainedStagingDirectory));
    }
    private void Finish(BackupDialogReport report) { Report = report; IsBusy = false; }
    private void RequireIdle() { if (IsBusy) { throw new InvalidOperationException("A backup operation is already running."); } }
    private void RequireOperation(BackupDialogOperation expected)
    {
        if (!IsBusy || Operation != expected) { throw new InvalidOperationException("The backup result does not match the running operation."); }
    }
    private static string PublicationKey(bool published, bool uncertain, string success) => !published ? "backup.resultNotPublished"
        : uncertain ? "backup.resultUncertain" : success;

    /// <summary>Requires a newly named ZIP output; no existence or filesystem mutation occurs in this UI helper.</summary>
    internal static string NewArchivePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path) || !string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
        { throw new ArgumentException("The new backup archive must have the ZIP extension.", nameof(path)); }
        return Path.GetFullPath(path);
    }

    /// <summary>Builds a new leaf path only; existence, private ACLs and physical path checks remain authoritative in the engine.</summary>
    internal static string NewExtractionDirectory(string parent, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parent);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Path.IsPathFullyQualified(parent) || name.EndsWith(' ') || name.EndsWith('.') || name != name.Trim()
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains('/') || name.Contains('\\') || name.Contains(':'))
        { throw new ArgumentException("The new extraction directory name is invalid.", nameof(name)); }
        int scalars = 0;
        ReadOnlySpan<char> remaining = name.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out Rune rune, out int consumed) != System.Buffers.OperationStatus.Done
                || Rune.IsControl(rune) || ++scalars > 80) { throw new ArgumentException("The new extraction directory name is invalid.", nameof(name)); }
            remaining = remaining[consumed..];
        }
        string first = name.Split('.')[0].TrimEnd(' ', '.').ToUpperInvariant();
        if (first is "CON" or "PRN" or "AUX" or "NUL" || ((first.StartsWith("COM", StringComparison.Ordinal) || first.StartsWith("LPT", StringComparison.Ordinal))
            && first.Length == 4 && "123456789¹²³".Contains(first[3], StringComparison.Ordinal)))
        { throw new ArgumentException("The new extraction directory name is reserved.", nameof(name)); }
        string fullParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        return Path.Combine(fullParent, name);
    }
}
