using System.Data;

namespace StudyDesk.Personal.Core;

/// <summary>Owns the separate offline personal database; every accepted mutation retains a transactional local revision.</summary>
/// <remarks>No account, page DTO, server transport, synchronization intent or background network operation is involved.</remarks>
public sealed partial class PersonalStudyStore : IDisposable
{
    /// <summary>Gets the fixed database name inside the application-owned data directory.</summary>
    public const string DatabaseFileName = "personal-study.sqlite3";
    private readonly string databasePath;
    private readonly TimeProvider clock;
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool initialized;
    private bool disposed;

    /// <summary>Uses an explicit absolute application data directory without accepting arbitrary database names or relative traversal.</summary>
    public PersonalStudyStore(string dataDirectory, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        if (!Path.IsPathFullyQualified(dataDirectory) || dataDirectory.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "." or ".."))
        { throw new ArgumentException("An absolute application data directory without traversal segments is required.", nameof(dataDirectory)); }
        string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory));
        if (string.Equals(directory, Path.GetPathRoot(directory), StringComparison.OrdinalIgnoreCase) || File.Exists(directory))
        { throw new ArgumentException("The personal store requires an application directory, not a filesystem root or file.", nameof(dataDirectory)); }
        databasePath = Path.Combine(directory, DatabaseFileName);
        ValidateStorageLocation();
        clock = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Reads active tasks, or active and trashed tasks when explicitly requested.</summary>
    public Task<IReadOnlyList<PersonalTask>> GetTasksAsync(bool includeTrashed = false, CancellationToken cancellationToken = default) =>
        GetManyAsync<PersonalTask>(PersonalItemKind.Task, includeTrashed, cancellationToken);

    /// <summary>Reads active calendar events, or includes reversible trash when explicitly requested.</summary>
    public Task<IReadOnlyList<PersonalCalendarEvent>> GetEventsAsync(bool includeTrashed = false, CancellationToken cancellationToken = default) =>
        GetManyAsync<PersonalCalendarEvent>(PersonalItemKind.CalendarEvent, includeTrashed, cancellationToken);

    /// <summary>Reads active exam records, or includes reversible trash when explicitly requested.</summary>
    public Task<IReadOnlyList<PersonalExam>> GetExamsAsync(bool includeTrashed = false, CancellationToken cancellationToken = default) =>
        GetManyAsync<PersonalExam>(PersonalItemKind.Exam, includeTrashed, cancellationToken);

    /// <summary>Reads one task including its current reversible trash state.</summary>
    public Task<PersonalTask?> GetTaskAsync(Guid id, CancellationToken cancellationToken = default) =>
        GetOneAsync<PersonalTask>(id, PersonalItemKind.Task, cancellationToken);

    /// <summary>Reads one calendar event including its current reversible trash state.</summary>
    public Task<PersonalCalendarEvent?> GetEventAsync(Guid id, CancellationToken cancellationToken = default) =>
        GetOneAsync<PersonalCalendarEvent>(id, PersonalItemKind.CalendarEvent, cancellationToken);

    /// <summary>Reads one exam record including its current reversible trash state.</summary>
    public Task<PersonalExam?> GetExamAsync(Guid id, CancellationToken cancellationToken = default) =>
        GetOneAsync<PersonalExam>(id, PersonalItemKind.Exam, cancellationToken);

    /// <summary>Creates at expected version zero, or atomically updates exactly the supplied version; completion history remains append-only.</summary>
    public Task<PersonalTask> SaveTaskAsync(PersonalTaskDraft draft, long expectedVersion, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        PersonalRules.ValidateText(draft.Id, draft.Title, draft.Notes);
        if (!Enum.IsDefined(draft.Priority) || !Enum.IsDefined(draft.State)) { throw new ArgumentException("The task priority or state is unsupported.", nameof(draft)); }
        return AccessAsync(true, async (connection, transaction) =>
        {
            PersonalTask? current = await ReadOneAsync<PersonalTask>(connection, transaction, draft.Id, PersonalItemKind.Task, cancellationToken).ConfigureAwait(false);
            RequireVersion(current, expectedVersion);
            RequireEditable(current);
            DateTimeOffset now = clock.GetUtcNow().ToUniversalTime();
            DateTimeOffset? completed = draft.State == PersonalTaskState.Completed
                ? current is { State: PersonalTaskState.Completed } ? current.CompletedAtUtc : now : null;
            PersonalTask saved = new(draft.Id, PersonalSchema.CurrentVersion, await NextLocalVersionAsync(connection, transaction!, draft.Id, expectedVersion, cancellationToken).ConfigureAwait(false), false, now,
                draft.Title.Trim(), draft.Notes, draft.Priority, draft.DueDate, draft.State, completed);
            await WriteRevisionAsync(connection, transaction!, PersonalItemKind.Task, saved, expectedVersion, cancellationToken).ConfigureAwait(false);
            if ((current?.State ?? PersonalTaskState.Open) != saved.State)
            {
                await WriteTransitionAsync(connection, transaction!, saved.Id, saved.Version,
                    saved.State == PersonalTaskState.Completed ? TaskTransitionKind.Completed : TaskTransitionKind.Reopened, now, cancellationToken).ConfigureAwait(false);
            }
            return saved;
        }, cancellationToken);
    }

    /// <summary>Saves an explicitly validated all-day or timed event without silently resolving an ambiguous daylight-saving offset.</summary>
    public Task<PersonalCalendarEvent> SaveEventAsync(PersonalCalendarDraft draft, long expectedVersion, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        PersonalRules.ValidateText(draft.Id, draft.Title, draft.Notes);
        var resolved = PersonalRules.ResolveSchedule(draft.Schedule);
        return AccessAsync(true, async (connection, transaction) =>
        {
            PersonalCalendarEvent? current = await ReadOneAsync<PersonalCalendarEvent>(connection, transaction, draft.Id, PersonalItemKind.CalendarEvent, cancellationToken).ConfigureAwait(false);
            RequireVersion(current, expectedVersion);
            RequireEditable(current);
            PersonalCalendarEvent saved = new(draft.Id, PersonalSchema.CurrentVersion, await NextLocalVersionAsync(connection, transaction!, draft.Id, expectedVersion, cancellationToken).ConfigureAwait(false), false,
                clock.GetUtcNow().ToUniversalTime(), draft.Title.Trim(), draft.Notes, resolved.Schedule, resolved.StartUtc, resolved.EndUtc);
            await WriteRevisionAsync(connection, transaction!, PersonalItemKind.CalendarEvent, saved, expectedVersion, cancellationToken).ConfigureAwait(false);
            return saved;
        }, cancellationToken);
    }

    /// <summary>Saves an explicit exam outcome; ordinary passed grades are included while recognized grades require a separate opt-in.</summary>
    public Task<PersonalExam> SaveExamAsync(PersonalExamDraft draft, long expectedVersion, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        PersonalRules.ValidateText(draft.Id, draft.Title, draft.Notes);
        PersonalRules.ValidateExam(draft.Credits, draft.Outcome, draft.Grade, draft.Honors, draft.IncludeRecognizedInAverage);
        return AccessAsync(true, async (connection, transaction) =>
        {
            PersonalExam? current = await ReadOneAsync<PersonalExam>(connection, transaction, draft.Id, PersonalItemKind.Exam, cancellationToken).ConfigureAwait(false);
            RequireVersion(current, expectedVersion);
            RequireEditable(current);
            PersonalExam saved = new(draft.Id, PersonalSchema.CurrentVersion, await NextLocalVersionAsync(connection, transaction!, draft.Id, expectedVersion, cancellationToken).ConfigureAwait(false), false,
                clock.GetUtcNow().ToUniversalTime(), draft.Title.Trim(), draft.Notes, draft.Credits, draft.Outcome, draft.ExamDate,
                draft.Grade, draft.Honors, draft.Outcome == ExamOutcome.Passed || draft.IncludeRecognizedInAverage);
            await WriteRevisionAsync(connection, transaction!, PersonalItemKind.Exam, saved, expectedVersion, cancellationToken).ConfigureAwait(false);
            return saved;
        }, cancellationToken);
    }

    /// <summary>Moves a task to reversible trash or restores it, retaining task transition history.</summary>
    public Task<PersonalTask> SetTaskTrashAsync(Guid id, bool trashed, long expectedVersion, CancellationToken cancellationToken = default) =>
        SetTrashAsync<PersonalTask>(id, PersonalItemKind.Task, trashed, expectedVersion,
            (item, version, now) => item with { Version = version, IsTrashed = trashed, UpdatedAtUtc = now }, cancellationToken);

    /// <summary>Moves an event to reversible trash or restores it without altering its dates or offsets.</summary>
    public Task<PersonalCalendarEvent> SetEventTrashAsync(Guid id, bool trashed, long expectedVersion, CancellationToken cancellationToken = default) =>
        SetTrashAsync<PersonalCalendarEvent>(id, PersonalItemKind.CalendarEvent, trashed, expectedVersion,
            (item, version, now) => item with { Version = version, IsTrashed = trashed, UpdatedAtUtc = now }, cancellationToken);

    /// <summary>Moves an exam to reversible trash or restores it; summaries subsequently recalculate from the active records.</summary>
    public Task<PersonalExam> SetExamTrashAsync(Guid id, bool trashed, long expectedVersion, CancellationToken cancellationToken = default) =>
        SetTrashAsync<PersonalExam>(id, PersonalItemKind.Exam, trashed, expectedVersion,
            (item, version, now) => item with { Version = version, IsTrashed = trashed, UpdatedAtUtc = now }, cancellationToken);

    /// <summary>Recalculates an indicative summary from the current durable active exam records.</summary>
    public async Task<ExamSummary> GetExamSummaryAsync(CancellationToken cancellationToken = default) =>
        PersonalQueries.Exams(await GetExamsAsync(cancellationToken: cancellationToken).ConfigureAwait(false));

    /// <summary>Rejects stale or missing expected versions before any item, history or revision is changed.</summary>
    private static void RequireVersion(IPersonalItem? current, long expected)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expected);
        if ((current?.Version ?? 0) != expected) { throw new DBConcurrencyException("The personal record changed; reload the current version before saving."); }
    }

    /// <summary>Requires restoration before changing a trashed item's user content.</summary>
    private static void RequireEditable(IPersonalItem? current)
    {
        if (current is { IsTrashed: true }) { throw new InvalidOperationException("Restore the personal record before editing it."); }
    }

    /// <summary>Releases the in-process gate after callers have awaited all accepted operations.</summary>
    public void Dispose()
    {
        if (disposed) { return; }
        disposed = true;
        gate.Dispose();
    }
}
