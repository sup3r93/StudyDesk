using System.IO;
using System.Security;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StudyDesk.Backup;

namespace StudyDesk.Desktop.Backup;

/// <summary>Classifies operational failures and selects only fixed resource keys without inspecting exception content.</summary>
internal static class BackupFailurePolicy
{
    /// <summary>Allows native error handling for expected engine, filesystem, format and platform failures.</summary>
    internal static bool IsExpected(Exception error) => error is BackupException or IOException or InvalidDataException
        or UnauthorizedAccessException or OperationCanceledException or ArgumentException or JsonException
        or SqliteException or SecurityException or NotSupportedException;

    /// <summary>Returns an allowlisted localized key; unknown codes and unexpected failures never become user-authored messages.</summary>
    internal static string ErrorKey(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error switch
        {
            OperationCanceledException => "backup.cancelled",
            BackupException backup => backup.Code switch
            {
                "private_storage_required" => "backup.privateStorageRequired",
                "output_exists" => "backup.outputExists",
                "output_in_source" => "backup.outputInSource",
                "backup_invalid" => "backup.invalidArchive",
                "limit_exceeded" => "backup.limitExceeded",
                "plan_stale" => "backup.planStale",
                "source_link" => "backup.sourceLink",
                "staging_retained" => "backup.stagingRetained",
                _ => "backup.failed",
            },
            UnauthorizedAccessException => "backup.accessDenied",
            IOException or InvalidDataException => "backup.ioFailed",
            _ => "backup.failed",
        };
    }
}
