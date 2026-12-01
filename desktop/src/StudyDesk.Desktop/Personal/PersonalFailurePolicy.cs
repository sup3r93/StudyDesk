using System.Data;
using System.IO;
using Microsoft.Data.Sqlite;

namespace StudyDesk.Desktop.Personal;

/// <summary>Classifies recoverable personal/native storage failures without treating invalid archives as ordinary IOException.</summary>
internal static class PersonalFailurePolicy
{
    /// <summary>Includes InvalidDataException explicitly because it derives from SystemException, not IOException.</summary>
    internal static bool IsExpected(Exception error) => error is InvalidDataException or IOException or UnauthorizedAccessException
        or SqliteException or DBConcurrencyException or ArgumentException or InvalidOperationException or OperationCanceledException or OverflowException;

    /// <summary>Publishes a successful editor close only after the actual operation finishes; expected failures retain the form.</summary>
    internal static async Task<Exception?> TryCompleteAsync(Func<Task> operation, Action publishSuccess)
    {
        try
        {
            await operation();
            publishSuccess();
            return null;
        }
        catch (Exception error) when (IsExpected(error)) { return error; }
    }

    /// <summary>Distinguishes an unsupported/corrupt archive from correctable form validation without exposing stored data.</summary>
    internal static string FormMessage(Exception error) => error is InvalidDataException ? "personal.invalidArchiveForm"
        : error is ArgumentException ? "personal.invalidInput" : "personal.saveFailed";
}
