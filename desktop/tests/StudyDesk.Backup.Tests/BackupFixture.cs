using System.Text.Json;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Storage;
using StudyDesk.Personal.Core;

namespace StudyDesk.Backup.Tests;

/// <summary>Owns only private synthetic temporary data, real SQLite stores and inert credentials/cache exclusion sentinels.</summary>
internal sealed class BackupFixture : IDisposable
{
    internal BackupFixture()
    {
        Owner = BackupPrivacy.CreatePrivateDirectory(Path.GetTempPath(), "StudyDesk.Backup.Tests-" + Guid.NewGuid().ToString("D"));
        Source = BackupPrivacy.CreatePrivateDirectory(Owner, "source");
        Output = BackupPrivacy.CreatePrivateDirectory(Owner, "output");
        Archive = Path.Combine(Output, "backup.studybackup");
        Extraction = Path.Combine(Output, "recovered");
        File.WriteAllText(Path.Combine(Owner, "outside-sentinel.txt"), "Synthetic external data sentinel.");
    }
    internal string Owner { get; }
    internal string Source { get; }
    internal string Output { get; }
    internal string Archive { get; }
    internal string Extraction { get; }
    internal string RecoveryRelative { get; private set; } = "";
    internal Guid Server { get; } = Guid.NewGuid();
    internal Guid Generation { get; } = Guid.NewGuid();

    internal async Task SeedAsync(bool personal = true)
    {
        using (SqliteLocalWorkspaceStore workspace = new(Source))
        {
            SpaceDto space = await workspace.SaveSpaceAsync(Guid.NewGuid(), "Synthetic backup space");
            Guid pageId = Guid.NewGuid();
            await workspace.SavePageAsync(pageId, space.Id, null, "Synthetic original", "{\"type\":\"doc\",\"content\":[]}");
            await workspace.GetPendingOperationsAsync();
            await workspace.SavePageAsync(pageId, space.Id, null, "Synthetic edited draft", "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\"}]}");
            PageDto page = (await workspace.GetPageAsync(pageId))!;
            await workspace.ApplySyncAsync(new SyncSnapshotResponse(Server, Generation, 5, [space], [page]), new SyncPushResponse(Generation, 5, []));
        }
        if (personal)
        {
            using PersonalStudyStore store = new(Source);
            PersonalTaskDraft task = new(Guid.NewGuid(), "Synthetic task", "Original task notes", TaskPriority.High, new DateOnly(2026, 10, 25), PersonalTaskState.Open);
            PersonalTask open = await store.SaveTaskAsync(task, 0);
            PersonalTask completed = await store.SaveTaskAsync(task with { State = PersonalTaskState.Completed }, open.Version);
            await store.SaveTaskAsync(task with { Notes = "Reopened task notes" }, completed.Version);
            await store.SaveEventAsync(new(Guid.NewGuid(), "Synthetic calendar", "", new AllDaySchedule(new(2026, 10, 25), new(2026, 10, 27))), 0);
            await store.SaveExamAsync(new(Guid.NewGuid(), "Synthetic exam", "", 6m, ExamOutcome.Passed, new(2026, 6, 1), 30, true), 0);
        }
        string recovery = BackupPrivacy.CreatePrivateDirectory(Source, "recovery");
        RecoveryRelative = "recovery/" + Guid.NewGuid().ToString("N") + "-" + Guid.NewGuid().ToString("N") + ".json";
        File.WriteAllBytes(Path.Combine(Source, RecoveryRelative), JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = "studydesk-conflict-recovery",
            formatVersion = 1,
            entity = new { id = Guid.NewGuid(), itemKind = "future-opaque-kind", futurePayload = "Preserved inert recovery content" },
        }));
        File.WriteAllText(Path.Combine(Source, ".env"), "SYNTHETIC_CONFIGURATION_EXCLUSION=true");
        File.WriteAllText(Path.Combine(Source, "device-token.bin"), "Synthetic credential exclusion marker, not a token.");
        File.WriteAllText(Path.Combine(Source, "connection.json"), "Synthetic association exclusion marker.");
        File.WriteAllText(Path.Combine(Source, "editor-startup.json"), "Synthetic diagnostic exclusion marker.");
        Directory.CreateDirectory(Path.Combine(Source, "browser-cache"));
        File.WriteAllText(Path.Combine(Source, "browser-cache", "cache.bin"), "Synthetic cache exclusion marker.");
    }

    internal static void Execute(string path, string sql)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    internal static IReadOnlyList<string> Rows(string path)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        List<string> tables = [];
        using (SqliteCommand command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_schema WHERE type='table' ORDER BY name;";
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read()) { tables.Add(reader.GetString(0)); }
        }
        List<string> rows = [];
        foreach (string table in tables)
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM \"" + table.Replace("\"", "\"\"", StringComparison.Ordinal) + "\" ORDER BY 1,2;";
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                object[] values = new object[reader.FieldCount];
                reader.GetValues(values);
                rows.Add(table + ":" + JsonSerializer.Serialize(values));
            }
        }
        return rows;
    }

    internal void AssertSentinel() => Xunit.Assert.Equal("Synthetic external data sentinel.", File.ReadAllText(Path.Combine(Owner, "outside-sentinel.txt")));
    public void Dispose()
    {
        string expected = Path.GetFullPath(Path.GetTempPath()) + "StudyDesk.Backup.Tests-";
        if (!Path.GetFullPath(Owner).StartsWith(expected, StringComparison.OrdinalIgnoreCase)) { throw new InvalidOperationException("The test fixture cleanup escaped its owner."); }
        Directory.Delete(Owner, recursive: true);
    }
}
