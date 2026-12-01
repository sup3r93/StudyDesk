using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Personal.Tests;

/// <summary>Exercises bounded v1 SQLite reads and exact UTF-8 through real public APIs using only synthetic temporary files.</summary>
public sealed class PersonalReadBoundaryTests
{
    private const int SnapshotLimit = 128 * 1024;

    /// <summary>All kinds and all three payload routes reject oversize, invalid UTF-8, BLOB and NULL before exposing or mutating data.</summary>
    [Theory]
    [InlineData(1, "oversize")]
    [InlineData(1, "utf8")]
    [InlineData(1, "blob")]
    [InlineData(1, "null")]
    [InlineData(2, "oversize")]
    [InlineData(2, "utf8")]
    [InlineData(2, "blob")]
    [InlineData(2, "null")]
    [InlineData(3, "oversize")]
    [InlineData(3, "utf8")]
    [InlineData(3, "blob")]
    [InlineData(3, "null")]
    public async Task InvalidPayloadFailsListsDetailsRevisionsAndMutationWithoutWrites(int kind, string mutation)
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open(new PersonalClock());
        IPersonalItem original = await SeedAsync(fixture, store, kind);
        if (mutation == "null") { await RelaxPayloadNullabilityAsync(fixture); }
        string expression = mutation switch
        {
            "oversize" => "CAST(zeroblob(131073) AS TEXT)",
            "utf8" => "CAST(X'FFFE' AS TEXT)",
            "blob" => "X'7B7D'",
            "null" => "NULL",
            _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
        };
        await ExecuteAsync(fixture, "UPDATE personal_items SET payload=" + expression + " WHERE id=$id; UPDATE personal_revisions SET payload=" + expression + " WHERE item_id=$id;",
            ("$id", original.Id.ToString("D")));
        string before = await FingerprintAsync(fixture);
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadManyAsync(store, kind));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadOneAsync(store, kind, original.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetRevisionsAsync(original.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => MutateAsync(store, kind, original.Id));
        Assert.Equal(before, await FingerprintAsync(fixture));
        Assert.Equal("Synthetic unrelated workspace sentinel.", File.ReadAllText(Path.Combine(fixture.DirectoryPath, "workspace.sqlite3")));
    }

    /// <summary>Exactly 128 KiB remains valid, raw revision whitespace survives and a later mutation keeps that original history intact.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ExactSnapshotByteBoundaryPreservesOriginalRevisionWhitespace(int kind)
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open(new PersonalClock());
        IPersonalItem original = await SeedAsync(fixture, store, kind);
        string raw = await PayloadAsync(fixture, original.Id);
        string padded = "\n" + raw + new string(' ', SnapshotLimit - Encoding.UTF8.GetByteCount(raw) - 1);
        Assert.Equal(SnapshotLimit, Encoding.UTF8.GetByteCount(padded));
        await ExecuteAsync(fixture, "UPDATE personal_items SET payload=$payload WHERE id=$id; UPDATE personal_revisions SET payload=$payload WHERE item_id=$id;",
            ("$payload", padded), ("$id", original.Id.ToString("D")));
        string before = await FingerprintAsync(fixture);
        Assert.Equal(original, await ReadOneAsync(store, kind, original.Id));
        Assert.Equal(original, Assert.Single(await ReadManyAsync(store, kind)));
        Assert.Equal(padded, Assert.Single(await store.GetRevisionsAsync(original.Id)).PayloadJson);
        Assert.Equal(before, await FingerprintAsync(fixture));
        await MutateAsync(store, kind, original.Id);
        IReadOnlyList<PersonalRevision> revisions = await store.GetRevisionsAsync(original.Id);
        Assert.Equal(2, revisions.Count);
        Assert.Equal(padded, revisions[0].PayloadJson);
        Assert.Equal(2, (await ReadOneAsync(store, kind, original.Id))!.Version);
    }

    /// <summary>The task history timestamp follows its own bounded TEXT/strict-UTF8 path without weakening the existing O parser.</summary>
    [Theory]
    [InlineData("valid")]
    [InlineData("oversize")]
    [InlineData("utf8")]
    [InlineData("blob")]
    [InlineData("null")]
    public async Task TaskHistoryTimestampsAreMeasuredBeforeReadingAndPreserveValidUtc(string mutation)
    {
        using PersonalFixture fixture = new();
        PersonalClock clock = new();
        using PersonalStudyStore store = fixture.Open(clock);
        PersonalTask task = await store.SaveTaskAsync(new(Guid.NewGuid(), "Synthetic completed", "", TaskPriority.None, null, PersonalTaskState.Completed), 0);
        if (mutation == "null")
        {
            await ExecuteAsync(fixture, """
                CREATE TABLE replacement_transitions(task_id TEXT,version INTEGER,transition_kind INTEGER,occurred_at TEXT,PRIMARY KEY(task_id,version));
                INSERT INTO replacement_transitions SELECT * FROM task_transitions;
                DROP TABLE task_transitions;
                ALTER TABLE replacement_transitions RENAME TO task_transitions;
                """);
        }
        if (mutation != "valid")
        {
            string expression = mutation switch
            {
                "oversize" => "CAST(zeroblob(65) AS TEXT)",
                "utf8" => "CAST(X'FFFE' AS TEXT)",
                "blob" => "X'3230'",
                "null" => "NULL",
                _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
            };
            await ExecuteAsync(fixture, "UPDATE task_transitions SET occurred_at=" + expression + " WHERE task_id=$id;", ("$id", task.Id.ToString("D")));
        }
        string before = await FingerprintAsync(fixture);
        if (mutation == "valid")
        {
            TaskTransition transition = Assert.Single(await store.GetTaskHistoryAsync(task.Id));
            Assert.Equal(clock.Now, transition.OccurredAtUtc);
            Assert.Equal(TaskTransitionKind.Completed, transition.Kind);
        }
        else { await Assert.ThrowsAsync<InvalidDataException>(() => store.GetTaskHistoryAsync(task.Id)); }
        Assert.Equal(before, await FingerprintAsync(fixture));
        Assert.Equal(task, await store.GetTaskAsync(task.Id));
    }

    /// <summary>Known GUID and revision-time metadata cannot bypass bounds by being materialized as unbounded strings.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OversizedKnownMetadataFailsWithoutChangingData(bool identifier)
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open(new PersonalClock());
        IPersonalItem original = await SeedAsync(fixture, store, 1);
        await ExecuteAsync(fixture, identifier
            ? "PRAGMA foreign_keys=OFF; UPDATE personal_items SET id=CAST(zeroblob(4096) AS TEXT) WHERE id=$id;"
            : "UPDATE personal_revisions SET recorded_at=CAST(zeroblob(4096) AS TEXT) WHERE item_id=$id;", ("$id", original.Id.ToString("D")));
        string before = await FingerprintAsync(fixture);
        if (identifier) { await Assert.ThrowsAsync<InvalidDataException>(() => store.GetTasksAsync()); }
        else { await Assert.ThrowsAsync<InvalidDataException>(() => store.GetRevisionsAsync(original.Id)); }
        Assert.Equal(before, await FingerprintAsync(fixture));
    }

    /// <summary>Two stores read coherent metadata/payload/time pairs while an independent WAL writer atomically alternates valid snapshots.</summary>
    [Fact]
    public async Task ConcurrentWalCommitsKeepAllPublicReadSnapshotsCoherent()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore first = fixture.Open(new PersonalClock());
        using PersonalStudyStore second = fixture.Open(new PersonalClock());
        PersonalTask task = await first.SaveTaskAsync(new(Guid.NewGuid(), "Synthetic initial", "", TaskPriority.None, null, PersonalTaskState.Completed), 0);
        await second.InitializeAsync();
        string raw = await PayloadAsync(fixture, task.Id);
        DateTimeOffset firstTime = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        DateTimeOffset secondTime = firstTime.AddSeconds(1);
        JsonObject a = JsonNode.Parse(raw)!.AsObject();
        a["title"] = "Synthetic Ω first";
        a["updatedAtUtc"] = firstTime.ToString("O", CultureInfo.InvariantCulture);
        a["completedAtUtc"] = firstTime.ToString("O", CultureInfo.InvariantCulture);
        JsonObject b = JsonNode.Parse(raw)!.AsObject();
        b["title"] = "Synthetic second";
        b["notes"] = new string('x', 1000);
        b["updatedAtUtc"] = secondTime.ToString("O", CultureInfo.InvariantCulture);
        b["state"] = "Open";
        b["completedAtUtc"] = null;
        string firstPayload = a.ToJsonString().Replace("\\u03A9", "Ω", StringComparison.Ordinal);
        string secondPayload = b.ToJsonString();
        Assert.Contains("Ω", firstPayload, StringComparison.Ordinal);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource readOnce = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task writer = Task.Run(async () =>
        {
            try
            {
                await using SqliteConnection connection = Connection(fixture, readOnly: false);
                await connection.OpenAsync();
                for (int iteration = 0; iteration < 64; iteration++)
                {
                    bool isFirst = iteration % 2 == 0;
                    using SqliteTransaction transaction = connection.BeginTransaction();
                    using SqliteCommand command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = """
                        UPDATE personal_items SET payload=$payload,updated_at=$at WHERE id=$id;
                        UPDATE personal_revisions SET payload=$payload,recorded_at=$at WHERE item_id=$id;
                        UPDATE task_transitions SET transition_kind=$kind,occurred_at=$at WHERE task_id=$id;
                        """;
                    command.Parameters.AddWithValue("$id", task.Id.ToString("D"));
                    command.Parameters.AddWithValue("$payload", isFirst ? firstPayload : secondPayload);
                    command.Parameters.AddWithValue("$at", (isFirst ? firstTime : secondTime).ToString("O", CultureInfo.InvariantCulture));
                    command.Parameters.AddWithValue("$kind", isFirst ? 0 : 1);
                    Assert.Equal(3, await command.ExecuteNonQueryAsync());
                    transaction.Commit();
                    started.TrySetResult();
                    if (iteration == 0) { await readOnce.Task.WaitAsync(TimeSpan.FromSeconds(15)); }
                    await Task.Yield();
                }
            }
            finally { started.TrySetResult(); }
        });
        Task[] readers = Enumerable.Range(0, 2).Select(index => Task.Run(async () =>
        {
            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                PersonalStudyStore store = index == 0 ? first : second;
                for (int iteration = 0; iteration < 16; iteration++)
                {
                    PersonalTask one = (await store.GetTaskAsync(task.Id))!;
                    Assert.Equal(one.Title.Contains('Ω') ? firstTime : secondTime, one.UpdatedAtUtc);
                    Assert.Single(await store.GetTasksAsync());
                    PersonalRevision revision = Assert.Single(await store.GetRevisionsAsync(task.Id));
                    Assert.True(revision.PayloadJson == firstPayload || revision.PayloadJson == secondPayload);
                    Assert.Equal(revision.PayloadJson == firstPayload ? firstTime : secondTime, revision.RecordedAtUtc);
                    TaskTransition transition = Assert.Single(await store.GetTaskHistoryAsync(task.Id));
                    Assert.Equal(transition.Kind == TaskTransitionKind.Completed ? firstTime : secondTime, transition.OccurredAtUtc);
                    readOnce.TrySetResult();
                    await Task.Yield();
                }
            }
            finally { readOnce.TrySetResult(); }
        })).ToArray();
        await Task.WhenAll(readers.Append(writer));
        Assert.Single(await first.GetRevisionsAsync(task.Id));
        Assert.Single(await first.GetTaskHistoryAsync(task.Id));
    }

    /// <summary>Pre-cancelled reads and mutations do not change existing data and leave the gate usable.</summary>
    [Fact]
    public async Task CancellationBeforeReadsOrMutationPreservesTheArchive()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open(new PersonalClock());
        IPersonalItem original = await SeedAsync(fixture, store, 1);
        string before = await FingerprintAsync(fixture);
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetTasksAsync(cancellationToken: cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetTaskAsync(original.Id, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetRevisionsAsync(original.Id, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetTaskHistoryAsync(original.Id, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SetTaskTrashAsync(original.Id, true, 1, cancelled.Token));
        Assert.Equal(before, await FingerprintAsync(fixture));
        Assert.Equal(original, await store.GetTaskAsync(original.Id));
    }

    /// <summary>Previously accepted empty UTF-8/UTF-16 databases retain their encoding and support every personal kind, read path and mutation.</summary>
    [Theory]
    [InlineData("UTF-8")]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public async Task PreexistingDatabaseEncodingSupportsAllPersonalOperationsWithoutConversion(string name)
    {
        using PersonalFixture fixture = new();
        await CreateEncodedDatabaseAsync(fixture, name);
        PersonalClock clock = new();
        using PersonalStudyStore store = fixture.Open(clock);
        PersonalTaskDraft draft = new(Guid.NewGuid(), "Synthetic Ω 🩺 task", "Unicode notes", TaskPriority.High, new(2028, 2, 29), PersonalTaskState.Open);
        PersonalTask open = await store.SaveTaskAsync(draft, 0);
        clock.Now = clock.Now.AddMinutes(1);
        PersonalTask completed = await store.SaveTaskAsync(draft with { State = PersonalTaskState.Completed }, open.Version);
        clock.Now = clock.Now.AddMinutes(1);
        PersonalTask reopened = await store.SaveTaskAsync(draft, completed.Version);
        PersonalCalendarEvent calendar = await store.SaveEventAsync(new(Guid.NewGuid(), "Synthetic event", "Ω 🩺", new AllDaySchedule(new(2028, 2, 29), new(2028, 3, 1))), 0);
        PersonalExam exam = await store.SaveExamAsync(new(Guid.NewGuid(), "Synthetic exam", "Ω 🩺", 6.25m, ExamOutcome.Passed, new(2028, 2, 29), 30, true), 0);
        string before = await FingerprintAsync(fixture);
        Assert.Equal(reopened, await store.GetTaskAsync(open.Id));
        Assert.Equal(calendar, await store.GetEventAsync(calendar.Id));
        Assert.Equal(exam, await store.GetExamAsync(exam.Id));
        Assert.Equal(reopened, Assert.Single(await store.GetTasksAsync()));
        Assert.Equal(calendar, Assert.Single(await store.GetEventsAsync()));
        Assert.Equal(exam, Assert.Single(await store.GetExamsAsync()));
        Assert.Equal(3, (await store.GetRevisionsAsync(open.Id)).Count);
        Assert.Single(await store.GetRevisionsAsync(calendar.Id));
        Assert.Single(await store.GetRevisionsAsync(exam.Id));
        Assert.Equal(2, (await store.GetTaskHistoryAsync(open.Id)).Count);
        Assert.Equal(before, await FingerprintAsync(fixture));
        PersonalTask trash = await store.SetTaskTrashAsync(open.Id, true, reopened.Version);
        Assert.True(trash.IsTrashed);
        Assert.False((await store.SetTaskTrashAsync(open.Id, false, trash.Version)).IsTrashed);
        Assert.Equal(name, await EncodingNameAsync(fixture));
        await using SqliteConnection connection = Connection(fixture, readOnly: true);
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT length(CAST(id AS BLOB)),length(CAST(recorded_at AS BLOB)) FROM personal_items JOIN personal_revisions ON item_id=id LIMIT 1;";
        using SqliteDataReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(name == "UTF-8" ? 36 : 72, reader.GetInt32(0));
        Assert.Equal(name == "UTF-8" ? 33 : 66, reader.GetInt32(1));
    }

    /// <summary>Logical UTF-8 limits stay exact even when UTF-16 physical bytes fit below the preliminary physical cap.</summary>
    [Theory]
    [InlineData("UTF-8", false)]
    [InlineData("UTF-8", true)]
    [InlineData("UTF-16le", false)]
    [InlineData("UTF-16le", true)]
    [InlineData("UTF-16be", false)]
    [InlineData("UTF-16be", true)]
    public async Task EncodedSnapshotsKeepExactLogicalLimitAndRawRevisionText(string name, bool plusOne)
    {
        using PersonalFixture fixture = new();
        await CreateEncodedDatabaseAsync(fixture, name);
        using PersonalStudyStore store = fixture.Open(new PersonalClock());
        PersonalTask original = await store.SaveTaskAsync(new(Guid.NewGuid(), "Synthetic Ω 🩺", "Ω 🩺", TaskPriority.None, null, PersonalTaskState.Open), 0);
        string raw = (await PayloadAsync(fixture, original.Id)).Replace("\\u03A9", "Ω", StringComparison.Ordinal)
            .Replace("\\uD83E\\uDE7A", "🩺", StringComparison.Ordinal);
        Assert.Contains("🩺", raw, StringComparison.Ordinal);
        int logicalLength = SnapshotLimit + (plusOne ? 1 : 0);
        string padded = "\n" + raw + new string(' ', logicalLength - Encoding.UTF8.GetByteCount(raw) - 1);
        Assert.Equal(logicalLength, Encoding.UTF8.GetByteCount(padded));
        await ExecuteAsync(fixture, "UPDATE personal_items SET payload=$payload WHERE id=$id; UPDATE personal_revisions SET payload=$payload WHERE item_id=$id;",
            ("$payload", padded), ("$id", original.Id.ToString("D")));
        string before = await FingerprintAsync(fixture);
        if (plusOne)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => store.GetTaskAsync(original.Id));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.GetTasksAsync());
            await Assert.ThrowsAsync<InvalidDataException>(() => store.GetRevisionsAsync(original.Id));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.SetTaskTrashAsync(original.Id, true, 1));
        }
        else
        {
            Assert.Equal(original, await store.GetTaskAsync(original.Id));
            Assert.Equal(original, Assert.Single(await store.GetTasksAsync()));
            Assert.Equal(padded, Assert.Single(await store.GetRevisionsAsync(original.Id)).PayloadJson);
        }
        Assert.Equal(before, await FingerprintAsync(fixture));
        Assert.Equal(name, await EncodingNameAsync(fixture));
    }

    /// <summary>Malformed UTF-16 TEXT bytes and incomplete code units never become replacement characters in personal snapshots.</summary>
    [Theory]
    [InlineData("UTF-16le", "00D8")]
    [InlineData("UTF-16be", "D800")]
    [InlineData("UTF-16le", "41")]
    [InlineData("UTF-16be", "41")]
    public async Task MalformedUtf16DatabaseTextIsRejectedWithoutWrites(string name, string hex)
    {
        using PersonalFixture fixture = new();
        await CreateEncodedDatabaseAsync(fixture, name);
        using PersonalStudyStore store = fixture.Open(new PersonalClock());
        PersonalTask task = await store.SaveTaskAsync(new(Guid.NewGuid(), "Synthetic malformed bytes", "", TaskPriority.None, null, PersonalTaskState.Open), 0);
        await ExecuteAsync(fixture, "UPDATE personal_items SET payload=CAST($bytes AS TEXT) WHERE id=$id; UPDATE personal_revisions SET payload=CAST($bytes AS TEXT) WHERE item_id=$id;",
            ("$bytes", Convert.FromHexString(hex)), ("$id", task.Id.ToString("D")));
        string before = await FingerprintAsync(fixture);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetTaskAsync(task.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetTasksAsync());
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetRevisionsAsync(task.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SetTaskTrashAsync(task.Id, true, 1));
        Assert.Equal(before, await FingerprintAsync(fixture));
    }

    /// <summary>UTF-16 revision and transition timestamps use the same strict decoder instead of a fixed UTF-8 assumption.</summary>
    [Theory]
    [InlineData("UTF-16le", "00D8")]
    [InlineData("UTF-16be", "D800")]
    public async Task MalformedUtf16HistoryTimestampIsRejectedWithoutWrites(string name, string hex)
    {
        using PersonalFixture fixture = new();
        await CreateEncodedDatabaseAsync(fixture, name);
        using PersonalStudyStore store = fixture.Open(new PersonalClock());
        PersonalTask task = await store.SaveTaskAsync(new(Guid.NewGuid(), "Synthetic time bytes", "", TaskPriority.None, null, PersonalTaskState.Completed), 0);
        await ExecuteAsync(fixture, "UPDATE personal_revisions SET recorded_at=CAST($bytes AS TEXT) WHERE item_id=$id; UPDATE task_transitions SET occurred_at=CAST($bytes AS TEXT) WHERE task_id=$id;",
            ("$bytes", Convert.FromHexString(hex)), ("$id", task.Id.ToString("D")));
        string before = await FingerprintAsync(fixture);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetRevisionsAsync(task.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.GetTaskHistoryAsync(task.Id));
        Assert.Equal(task, await store.GetTaskAsync(task.Id));
        Assert.Equal(before, await FingerprintAsync(fixture));
    }

    private static async Task CreateEncodedDatabaseAsync(PersonalFixture fixture, string name)
    {
        Assert.True(name is "UTF-8" or "UTF-16le" or "UTF-16be");
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder
        {
            DataSource = fixture.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        // The allowlist above is test-owned; persisting then dropping a table retains the requested file encoding.
        command.CommandText = "PRAGMA encoding='" + name + "'; CREATE TABLE encoding_marker(id INTEGER); DROP TABLE encoding_marker;";
        await command.ExecuteNonQueryAsync();
        Assert.Equal(name, await EncodingNameAsync(fixture));
    }

    private static async Task<string> EncodingNameAsync(PersonalFixture fixture)
    {
        await using SqliteConnection connection = Connection(fixture, readOnly: true);
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA encoding;";
        return (string)(await command.ExecuteScalarAsync())!;
    }
    private static async Task<IPersonalItem> SeedAsync(PersonalFixture fixture, PersonalStudyStore store, int kind)
    {
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "workspace.sqlite3"), "Synthetic unrelated workspace sentinel.");
        return kind switch
        {
            1 => await store.SaveTaskAsync(new(Guid.NewGuid(), "Synthetic boundary task", "Ω notes", TaskPriority.High, new(2028, 2, 29), PersonalTaskState.Open), 0),
            2 => await store.SaveEventAsync(new(Guid.NewGuid(), "Synthetic boundary event", "Ω notes", new AllDaySchedule(new(2028, 2, 29), new(2028, 3, 1))), 0),
            3 => await store.SaveExamAsync(new(Guid.NewGuid(), "Synthetic boundary exam", "Ω notes", 6.25m, ExamOutcome.Passed, new(2028, 2, 29), 30, true), 0),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static async Task<IPersonalItem?> ReadOneAsync(PersonalStudyStore store, int kind, Guid id) => kind switch
    {
        1 => await store.GetTaskAsync(id),
        2 => await store.GetEventAsync(id),
        3 => await store.GetExamAsync(id),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static async Task<IPersonalItem[]> ReadManyAsync(PersonalStudyStore store, int kind) => kind switch
    {
        1 => (await store.GetTasksAsync()).Cast<IPersonalItem>().ToArray(),
        2 => (await store.GetEventsAsync()).Cast<IPersonalItem>().ToArray(),
        3 => (await store.GetExamsAsync()).Cast<IPersonalItem>().ToArray(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static Task MutateAsync(PersonalStudyStore store, int kind, Guid id) => kind switch
    {
        1 => store.SaveTaskAsync(new(id, "Synthetic mutation", "", TaskPriority.None, null, PersonalTaskState.Completed), 1),
        2 => store.SaveEventAsync(new(id, "Synthetic mutation", "", new AllDaySchedule(new(2028, 3, 1), new(2028, 3, 2))), 1),
        3 => store.SaveExamAsync(new(id, "Synthetic mutation", "", 6.25m, ExamOutcome.Passed, null, 30, true), 1),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static async Task RelaxPayloadNullabilityAsync(PersonalFixture fixture) => await ExecuteAsync(fixture, """
        CREATE TABLE replacement_items(id TEXT PRIMARY KEY,kind INTEGER,version INTEGER,is_trashed INTEGER,payload TEXT,updated_at TEXT);
        INSERT INTO replacement_items SELECT * FROM personal_items;
        CREATE TABLE replacement_revisions(item_id TEXT,kind INTEGER,version INTEGER,payload TEXT,recorded_at TEXT,PRIMARY KEY(item_id,version));
        INSERT INTO replacement_revisions SELECT * FROM personal_revisions;
        DROP TABLE personal_revisions;
        DROP TABLE personal_items;
        ALTER TABLE replacement_items RENAME TO personal_items;
        ALTER TABLE replacement_revisions RENAME TO personal_revisions;
        """);

    private static SqliteConnection Connection(PersonalFixture fixture, bool readOnly) => new(new SqliteConnectionStringBuilder
    {
        DataSource = fixture.DatabasePath,
        Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
        Pooling = false,
        DefaultTimeout = 5,
    }.ToString());

    private static async Task ExecuteAsync(PersonalFixture fixture, string sql, params (string Name, object Value)[] parameters)
    {
        await using SqliteConnection connection = Connection(fixture, readOnly: false);
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object value) in parameters) { command.Parameters.AddWithValue(name, value); }
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> PayloadAsync(PersonalFixture fixture, Guid id)
    {
        await using SqliteConnection connection = Connection(fixture, readOnly: true);
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM personal_items WHERE id=$id;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<string> FingerprintAsync(PersonalFixture fixture)
    {
        string bytes = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fixture.DatabasePath)));
        await using SqliteConnection connection = Connection(fixture, readOnly: true);
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT (SELECT count(*) FROM personal_items),(SELECT total(version) FROM personal_items),
                (SELECT count(*) FROM personal_revisions),(SELECT total(version) FROM personal_revisions),
                (SELECT count(*) FROM task_transitions);
            """;
        using SqliteDataReader reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return bytes + ":" + string.Join(":", Enumerable.Range(0, reader.FieldCount).Select(index => Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture)));
    }
}
