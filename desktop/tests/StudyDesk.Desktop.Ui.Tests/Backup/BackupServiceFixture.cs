using System.IO;
using Microsoft.Data.Sqlite;
using StudyDesk.Desktop.Configuration;
using StudyDesk.Desktop.Core.Storage;

namespace StudyDesk.Desktop.Ui.Tests.Backup;

/// <summary>Owns private synthetic temporary sources and outputs without reading any configured application directory.</summary>
internal sealed class BackupServiceFixture : IDisposable
{
    internal BackupServiceFixture()
    {
        Owner = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StudyDesk-backup-service-" + Guid.NewGuid().ToString("N")));
        PrivateDirectoryPolicy.Ensure(Owner);
        Source = Path.Combine(Owner, "source");
        Output = Path.Combine(Owner, "output");
        PrivateDirectoryPolicy.Ensure(Source);
        PrivateDirectoryPolicy.Ensure(Output);
        File.WriteAllText(Path.Combine(Owner, "outside-sentinel.txt"), "Synthetic external preservation sentinel.");
    }

    internal string Owner { get; }
    internal string Source { get; }
    internal string Output { get; }
    internal string Archive => Path.Combine(Output, "synthetic.studydesk-backup");
    internal string Extraction => Path.Combine(Output, "inert-recovery");
    internal string Workspace => Path.Combine(Source, "workspace.sqlite3");

    internal async Task SeedAsync()
    {
        using SqliteLocalWorkspaceStore store = new(Source);
        Guid space = Guid.NewGuid();
        Guid page = Guid.NewGuid();
        await store.SaveSpaceAsync(space, "Synthetic backup service space");
        await store.SavePageAsync(page, space, null, "Synthetic original", "{\"type\":\"doc\",\"content\":[]}");
        await store.GetPendingOperationsAsync();
        await store.SavePageAsync(page, space, null, "Synthetic later edit", "{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\"}]}");
        File.WriteAllText(Path.Combine(Source, "connection.json"), "Synthetic association exclusion sentinel.");
        File.WriteAllText(Path.Combine(Source, "device-token.bin"), "Synthetic credential exclusion sentinel.");
        File.WriteAllText(Path.Combine(Source, ".env"), "SYNTHETIC_EXCLUSION_SENTINEL=true");
        File.WriteAllText(Path.Combine(Source, "editor-startup.json"), "Synthetic diagnostic exclusion sentinel.");
        Directory.CreateDirectory(Path.Combine(Source, "browser-cache"));
        File.WriteAllText(Path.Combine(Source, "browser-cache", "cache.bin"), "Synthetic cache exclusion sentinel.");
    }

    internal static IReadOnlyList<string> Rows(string database)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder
        {
            DataSource = database,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT 'entity:' || payload FROM entities
            UNION ALL SELECT 'revision:' || payload FROM local_revisions
            UNION ALL SELECT 'outbox:' || operation_json FROM outbox
            UNION ALL SELECT 'sent:' || operation_json FROM sent_operations
            ORDER BY 1;
            """;
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> rows = [];
        while (reader.Read()) { rows.Add(reader.GetString(0)); }
        return rows;
    }

    internal void AssertSentinels()
    {
        Xunit.Assert.Equal("Synthetic external preservation sentinel.", File.ReadAllText(Path.Combine(Owner, "outside-sentinel.txt")));
        Xunit.Assert.Equal("Synthetic association exclusion sentinel.", File.ReadAllText(Path.Combine(Source, "connection.json")));
        Xunit.Assert.Equal("Synthetic credential exclusion sentinel.", File.ReadAllText(Path.Combine(Source, "device-token.bin")));
    }

    public void Dispose()
    {
        string resolved = Path.GetFullPath(Owner);
        string temporaryParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        if (!string.Equals(Path.GetDirectoryName(resolved), temporaryParent, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(resolved).StartsWith("StudyDesk-backup-service-", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The synthetic backup cleanup escaped its temporary owner.");
        }
        Directory.Delete(resolved, recursive: true);
    }
}
