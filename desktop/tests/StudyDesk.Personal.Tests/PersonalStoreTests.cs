using System.Data;
using Microsoft.Data.Sqlite;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Personal.Tests;

/// <summary>Checks actual disk persistence, writer conflicts, rollback and strict personal-data boundaries.</summary>
public sealed class PersonalStoreTests
{
    /// <summary>All three kinds survive complete store restarts while an unrelated shared database stays byte-identical.</summary>
    [Fact]
    public async Task SeparatePersonalRecordsSurviveRestartWithoutTouchingSharedWorkspace()
    {
        using PersonalFixture fixture = new();
        string shared = Path.Combine(fixture.DirectoryPath, "workspace.sqlite3");
        byte[] sentinel = "Unrelated shared workspace sentinel"u8.ToArray();
        await File.WriteAllBytesAsync(shared, sentinel);
        PersonalTask task;
        PersonalCalendarEvent calendar;
        PersonalExam exam;
        using (PersonalStudyStore first = fixture.Open())
        {
            task = await first.SaveTaskAsync(TaskDraft(), 0);
            calendar = await first.SaveEventAsync(EventDraft(), 0);
            exam = await first.SaveExamAsync(ExamDraft(), 0);
        }
        using (PersonalStudyStore restarted = fixture.Open())
        {
            Assert.Equal(task, await restarted.GetTaskAsync(task.Id));
            Assert.Equal(calendar, await restarted.GetEventAsync(calendar.Id));
            Assert.Equal(exam, await restarted.GetExamAsync(exam.Id));
            Assert.Single(await restarted.GetRevisionsAsync(task.Id));
            Assert.Single(await restarted.GetRevisionsAsync(calendar.Id));
            Assert.Single(await restarted.GetRevisionsAsync(exam.Id));
        }
        Assert.Equal(sentinel, await File.ReadAllBytesAsync(shared));
        Assert.True(File.Exists(fixture.DatabasePath));
    }

    /// <summary>Editing a completed task preserves its completion instant; reopening clears only the current marker.</summary>
    [Fact]
    public async Task CompleteReopenCompletePreservesEveryHistoricalTransitionAcrossTrashAndRestart()
    {
        using PersonalFixture fixture = new();
        PersonalClock clock = new();
        PersonalTaskDraft draft = TaskDraft();
        DateTimeOffset firstCompletion;
        DateTimeOffset secondCompletion;
        using (PersonalStudyStore store = fixture.Open(clock))
        {
            PersonalTask open = await store.SaveTaskAsync(draft, 0);
            Assert.Null(open.CompletedAtUtc);
            clock.Now = clock.Now.AddHours(1);
            PersonalTask completed = await store.SaveTaskAsync(draft with { State = PersonalTaskState.Completed }, open.Version);
            firstCompletion = clock.Now;
            Assert.Equal(firstCompletion, completed.CompletedAtUtc);
            clock.Now = clock.Now.AddHours(1);
            PersonalTask edited = await store.SaveTaskAsync(draft with { State = PersonalTaskState.Completed, Notes = "Edited notes" }, completed.Version);
            Assert.Equal(firstCompletion, edited.CompletedAtUtc);
            PersonalTask reopened = await store.SaveTaskAsync(draft, edited.Version);
            Assert.Null(reopened.CompletedAtUtc);
            clock.Now = clock.Now.AddHours(1);
            PersonalTask completedAgain = await store.SaveTaskAsync(draft with { State = PersonalTaskState.Completed }, reopened.Version);
            secondCompletion = clock.Now;
            Assert.Equal(secondCompletion, completedAgain.CompletedAtUtc);
            PersonalTask trash = await store.SetTaskTrashAsync(draft.Id, true, completedAgain.Version);
            await store.SetTaskTrashAsync(draft.Id, false, trash.Version);
        }
        using PersonalStudyStore restarted = fixture.Open();
        IReadOnlyList<TaskTransition> history = await restarted.GetTaskHistoryAsync(draft.Id);
        Assert.Collection(history,
            item => { Assert.Equal(TaskTransitionKind.Completed, item.Kind); Assert.Equal(2, item.Version); Assert.Equal(firstCompletion, item.OccurredAtUtc); },
            item => { Assert.Equal(TaskTransitionKind.Reopened, item.Kind); Assert.Equal(4, item.Version); },
            item => { Assert.Equal(TaskTransitionKind.Completed, item.Kind); Assert.Equal(5, item.Version); Assert.Equal(secondCompletion, item.OccurredAtUtc); });
        Assert.Equal(7, (await restarted.GetRevisionsAsync(draft.Id)).Count);
    }

    /// <summary>Two independent store instances cannot both overwrite the same observed task version.</summary>
    [Fact]
    public async Task CompetingInstancesPermitExactlyOneCasWinnerAndRetainTheOriginalRevision()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore first = fixture.Open();
        using PersonalStudyStore second = fixture.Open();
        PersonalTaskDraft draft = TaskDraft();
        PersonalTask original = await first.SaveTaskAsync(draft, 0);
        await second.InitializeAsync();
        Task<bool> a = Task.Run(() => AttemptAsync(first, draft with { Title = "Writer A" }, original.Version));
        Task<bool> b = Task.Run(() => AttemptAsync(second, draft with { Title = "Writer B" }, original.Version));
        bool[] results = await Task.WhenAll(a, b);
        Assert.Single(results, result => result);
        Assert.Single(results, result => !result);
        PersonalTask winner = (await first.GetTaskAsync(draft.Id))!;
        Assert.Equal(2, winner.Version);
        Assert.Equal(results[0] ? "Writer A" : "Writer B", winner.Title);
        IReadOnlyList<PersonalRevision> revisions = await second.GetRevisionsAsync(draft.Id);
        Assert.Equal(2, revisions.Count);
        Assert.Contains("Synthetic task", revisions[0].PayloadJson, StringComparison.Ordinal);
        await Assert.ThrowsAsync<DBConcurrencyException>(() => first.SaveTaskAsync(draft, 0));

        static async Task<bool> AttemptAsync(PersonalStudyStore store, PersonalTaskDraft next, long expected)
        {
            try { await store.SaveTaskAsync(next, expected); return true; }
            catch (DBConcurrencyException) { return false; }
        }
    }

    /// <summary>A real SQLite error after the item upsert rolls back the item, revision and completion history together.</summary>
    [Fact]
    public async Task RevisionFailureRollsBackTheWholeMutationAndAllowsAnExplicitRetry()
    {
        using PersonalFixture fixture = new();
        PersonalTaskDraft draft = TaskDraft();
        PersonalTask original;
        using (PersonalStudyStore store = fixture.Open())
        {
            original = await store.SaveTaskAsync(draft, 0);
            await fixture.SqlAsync("CREATE TRIGGER fail_revision BEFORE INSERT ON personal_revisions WHEN NEW.version=2 BEGIN SELECT RAISE(ABORT,'Synthetic revision failure'); END;");
            await Assert.ThrowsAsync<SqliteException>(() => store.SaveTaskAsync(draft with { State = PersonalTaskState.Completed }, original.Version));
        }
        using PersonalStudyStore restarted = fixture.Open();
        Assert.Equal(original, await restarted.GetTaskAsync(draft.Id));
        Assert.Single(await restarted.GetRevisionsAsync(draft.Id));
        Assert.Empty(await restarted.GetTaskHistoryAsync(draft.Id));
        await fixture.SqlAsync("DROP TRIGGER fail_revision;");
        PersonalTask retried = await restarted.SaveTaskAsync(draft with { State = PersonalTaskState.Completed }, original.Version);
        Assert.Equal(2, retried.Version);
        Assert.Single(await restarted.GetTaskHistoryAsync(draft.Id));
    }

    /// <summary>Trash excludes each record from active reads while restoration preserves content and adds a recovery revision.</summary>
    [Fact]
    public async Task TrashAndRestoreAreReversibleForAllKindsAndCannotBeBypassedBySavingContent()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        PersonalTaskDraft taskDraft = TaskDraft();
        PersonalCalendarDraft eventDraft = EventDraft();
        PersonalExamDraft examDraft = ExamDraft();
        PersonalTask task = await store.SaveTaskAsync(taskDraft, 0);
        PersonalCalendarEvent calendar = await store.SaveEventAsync(eventDraft, 0);
        PersonalExam exam = await store.SaveExamAsync(examDraft, 0);
        PersonalTask trashedTask = await store.SetTaskTrashAsync(task.Id, true, 1);
        PersonalCalendarEvent trashedEvent = await store.SetEventTrashAsync(calendar.Id, true, 1);
        PersonalExam trashedExam = await store.SetExamTrashAsync(exam.Id, true, 1);
        Assert.Empty(await store.GetTasksAsync());
        Assert.Empty(await store.GetEventsAsync());
        Assert.Empty(await store.GetExamsAsync());
        Assert.Single(await store.GetTasksAsync(true));
        Assert.Single(await store.GetEventsAsync(true));
        Assert.Single(await store.GetExamsAsync(true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveTaskAsync(taskDraft, trashedTask.Version));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveEventAsync(eventDraft, trashedEvent.Version));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveExamAsync(examDraft, trashedExam.Version));
        PersonalTask restoredTask = await store.SetTaskTrashAsync(task.Id, false, trashedTask.Version);
        PersonalCalendarEvent restoredEvent = await store.SetEventTrashAsync(calendar.Id, false, trashedEvent.Version);
        PersonalExam restoredExam = await store.SetExamTrashAsync(exam.Id, false, trashedExam.Version);
        Assert.Equal(task.Notes, restoredTask.Notes);
        Assert.Equal(calendar.Schedule, restoredEvent.Schedule);
        Assert.Equal(exam.Grade, restoredExam.Grade);
        Assert.Equal(3, (await store.GetRevisionsAsync(task.Id)).Count);
        Assert.Equal(3, (await store.GetRevisionsAsync(calendar.Id)).Count);
        Assert.Equal(3, (await store.GetRevisionsAsync(exam.Id)).Count);
    }

    /// <summary>Configuration cannot escape via a relative path, parent traversal, filesystem root or a selected existing file.</summary>
    [Fact]
    public async Task OnlyAnExplicitApplicationDirectoryCanOwnTheFixedPersonalDatabase()
    {
        using PersonalFixture fixture = new();
        Assert.Throws<ArgumentException>(() => new PersonalStudyStore("relative-directory"));
        Assert.Throws<ArgumentException>(() => new PersonalStudyStore(Path.Combine(fixture.DirectoryPath, "..", "outside")));
        Assert.Throws<ArgumentException>(() => new PersonalStudyStore(Path.GetPathRoot(fixture.DirectoryPath)!));
        string shared = Path.Combine(fixture.DirectoryPath, "workspace.sqlite3");
        await File.WriteAllTextAsync(shared, "Unrelated data");
        Assert.Throws<ArgumentException>(() => new PersonalStudyStore(shared));
        Assert.Equal("Unrelated data", await File.ReadAllTextAsync(shared));
        Assert.False(File.Exists(fixture.DatabasePath));
    }

    /// <summary>Unknown versions/fields, malformed dates and inconsistent metadata stay unreadable instead of being coerced.</summary>
    [Theory]
    [InlineData("json_set(payload,'$.formatVersion',2)")]
    [InlineData("json_remove(payload,'$.notes')")]
    [InlineData("json_set(payload,'$.priority','urgent')")]
    [InlineData("json_set(payload,'$.extra',1)")]
    [InlineData("json_set(payload,'$.dueDate','2026-02-30')")]
    [InlineData("json_set(payload,'$.version',4)")]
    [InlineData("substr(payload,1,length(payload)-1) || ',\"version\":1}'")]
    public async Task InvalidPersistedContractsAreRejectedWithoutDiscardingRecoveryRevisions(string expression)
    {
        using PersonalFixture fixture = new();
        Guid id;
        using (PersonalStudyStore store = fixture.Open())
        { id = (await store.SaveTaskAsync(TaskDraft(), 0)).Id; }
        await fixture.SqlAsync("UPDATE personal_items SET payload=" + expression + ";");
        using PersonalStudyStore restarted = fixture.Open();
        await Assert.ThrowsAsync<InvalidDataException>(() => restarted.GetTaskAsync(id));
        Assert.Single(await restarted.GetRevisionsAsync(id));
    }

    /// <summary>An unrelated SQLite database at the fixed filename is refused before any persistent pragma or schema change.</summary>
    [Fact]
    public async Task UnrelatedDatabaseIsRejectedWithoutChangingItsBytes()
    {
        using PersonalFixture fixture = new();
        await fixture.SqlAsync("CREATE TABLE unrelated(value TEXT); INSERT INTO unrelated VALUES('Synthetic sentinel');");
        byte[] before = await File.ReadAllBytesAsync(fixture.DatabasePath);
        using PersonalStudyStore store = fixture.Open();
        await Assert.ThrowsAsync<InvalidDataException>(() => store.InitializeAsync());
        Assert.Equal(before, await File.ReadAllBytesAsync(fixture.DatabasePath));
    }

    /// <summary>A future schema is rejected on reopening, without presenting partial data as the current format.</summary>
    [Fact]
    public async Task FutureDatabaseSchemaCannotBeSilentlyOpenedOrDowngraded()
    {
        using PersonalFixture fixture = new();
        using (PersonalStudyStore store = fixture.Open()) { await store.SaveTaskAsync(TaskDraft(), 0); }
        await fixture.SqlAsync("PRAGMA user_version=2;");
        using PersonalStudyStore restarted = fixture.Open();
        await Assert.ThrowsAsync<InvalidDataException>(() => restarted.InitializeAsync());
    }

    /// <summary>A canceled write does not create an item or recoverable revision; identities cannot change kind.</summary>
    [Fact]
    public async Task CanceledWritesAndKindCollisionsCannotPartiallyCreateRecords()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        using CancellationTokenSource canceled = new();
        canceled.Cancel();
        PersonalTaskDraft draft = TaskDraft();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveTaskAsync(draft, 0, canceled.Token));
        await Assert.ThrowsAsync<ArgumentException>(() => store.GetTaskHistoryAsync(Guid.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => store.GetRevisionsAsync(Guid.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => store.SetTaskTrashAsync(Guid.Empty, true, 0));
        Assert.Null(await store.GetTaskAsync(draft.Id));
        Assert.Empty(await store.GetRevisionsAsync(draft.Id));
        PersonalTask task = await store.SaveTaskAsync(draft, 0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveEventAsync(EventDraft() with { Id = task.Id }, 0));
        Assert.Equal(task, await store.GetTaskAsync(task.Id));
    }

    /// <summary>Supplies an empty synthetic task without personal or clinical content.</summary>
    private static PersonalTaskDraft TaskDraft() => new(Guid.NewGuid(), "Synthetic task", "", TaskPriority.None, new DateOnly(2026, 10, 25), PersonalTaskState.Open);
    /// <summary>Supplies a valid synthetic exclusive date interval.</summary>
    private static PersonalCalendarDraft EventDraft() => new(Guid.NewGuid(), "Synthetic event", "", new AllDaySchedule(new(2026, 10, 25), new(2026, 10, 26)));
    /// <summary>Supplies an ordinary explicitly graded synthetic exam.</summary>
    private static PersonalExamDraft ExamDraft() => new(Guid.NewGuid(), "Synthetic exam", "", 6m, ExamOutcome.Passed, new DateOnly(2026, 6, 1), 24, false);
}
