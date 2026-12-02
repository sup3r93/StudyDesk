using Microsoft.Data.Sqlite;
using StudyDesk.Personal.Core;

namespace StudyDesk.Personal.Tests;

/// <summary>Owns transparent synthetic test storage below the operating system's temporary directory.</summary>
internal sealed class PersonalFixture : IDisposable
{
    private readonly string parent = Path.Combine(Path.GetTempPath(), "StudyDesk.Personal.Tests");
    internal string DirectoryPath { get; }
    internal string DatabasePath => Path.Combine(DirectoryPath, PersonalStudyStore.DatabaseFileName);

    internal PersonalFixture()
    {
        DirectoryPath = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
    }

    internal PersonalStudyStore Open(TimeProvider? clock = null) => new(DirectoryPath, clock);

    /// <summary>Injects a fixed synthetic failure or contract corruption without depending on implementation callbacks.</summary>
    internal async Task SqlAsync(string sql)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString());
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public void Dispose()
    {
        string resolved = Path.GetFullPath(DirectoryPath);
        string prefix = Path.GetFullPath(parent) + Path.DirectorySeparatorChar;
        if (!resolved.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { throw new InvalidOperationException("The synthetic cleanup directory escaped its owner."); }
        Directory.Delete(resolved, recursive: true);
    }
}

/// <summary>Provides deterministic completion/reopening timestamps without changing the process clock or time zone.</summary>
internal sealed class PersonalClock : TimeProvider
{
    internal DateTimeOffset Now { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}
