using System.Text.Json.Serialization;

namespace StudyDesk.Personal.Core;

/// <summary>Defines the persisted personal-data format independently of shared pages or server capabilities.</summary>
public static class PersonalSchema
{
    /// <summary>Gets the supported personal snapshot format version, independently of the database schema.</summary>
    public const int CurrentVersion = 1;
}

/// <summary>Distinguishes personal records without sharing page identities or synchronization contracts.</summary>
public enum PersonalItemKind
{
    /// <summary>A personal task.</summary>
    Task = 1,
    /// <summary>A personal calendar event.</summary>
    CalendarEvent = 2,
    /// <summary>A personal exam record.</summary>
    Exam = 3,
}

/// <summary>Provides explicit task priorities; none does not imply an inferred urgency.</summary>
public enum TaskPriority
{
    /// <summary>No priority was selected.</summary>
    None,
    /// <summary>Low priority.</summary>
    Low,
    /// <summary>Medium priority.</summary>
    Medium,
    /// <summary>High priority.</summary>
    High,
}

/// <summary>Contains the two supported task states.</summary>
public enum PersonalTaskState
{
    /// <summary>The task is open.</summary>
    Open,
    /// <summary>The task is completed.</summary>
    Completed,
}

/// <summary>Records explicit completion and reopening actions without overwriting their history.</summary>
public enum TaskTransitionKind
{
    /// <summary>The task became completed.</summary>
    Completed,
    /// <summary>A completed task was reopened.</summary>
    Reopened,
}

/// <summary>Describes an exam outcome without inventing a numeric grade for ungraded outcomes.</summary>
public enum ExamOutcome
{
    /// <summary>The exam is planned and grants no earned credits.</summary>
    Planned,
    /// <summary>The exam was passed with a numeric grade.</summary>
    Passed,
    /// <summary>The exam was passed without a numeric grade.</summary>
    PassFail,
    /// <summary>Credits were recognized, with an optional explicitly supplied grade.</summary>
    Recognized,
    /// <summary>The attempt failed and grants no earned credits.</summary>
    Failed,
}

/// <summary>Exposes immutable identity, concurrency and trash metadata shared only by personal records.</summary>
public interface IPersonalItem
{
    /// <summary>Gets the stable local identity.</summary>
    Guid Id { get; }
    /// <summary>Gets the exact supported persisted format version.</summary>
    int FormatVersion { get; }
    /// <summary>Gets the monotonically increasing local compare-and-swap version.</summary>
    long Version { get; }
    /// <summary>Gets whether the item is in reversible trash.</summary>
    bool IsTrashed { get; }
    /// <summary>Gets the UTC timestamp of its last committed revision.</summary>
    DateTimeOffset UpdatedAtUtc { get; }
}

/// <summary>Defines either a date-only span or explicit local wall-clock times with a system time zone.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "scheduleKind")]
[JsonDerivedType(typeof(AllDaySchedule), "allDay")]
[JsonDerivedType(typeof(TimedSchedule), "timed")]
public abstract record CalendarSchedule;

/// <summary>Defines an all-day interval whose end is exclusive and never passes through a time-zone conversion.</summary>
/// <param name="Start">First included calendar date.</param>
/// <param name="EndExclusive">First excluded calendar date.</param>
public sealed record AllDaySchedule(DateOnly Start, DateOnly EndExclusive) : CalendarSchedule;

/// <summary>Defines local unspecified times and explicit offsets when daylight-saving time is ambiguous.</summary>
/// <param name="LocalStart">Start wall-clock time with DateTimeKind.Unspecified.</param>
/// <param name="LocalEnd">End wall-clock time with DateTimeKind.Unspecified.</param>
/// <param name="TimeZoneId">An installed IANA or Windows time-zone identifier.</param>
/// <param name="StartOffset">Required for an ambiguous start; persisted snapshots always contain the resolved offset.</param>
/// <param name="EndOffset">Required for an ambiguous end; persisted snapshots always contain the resolved offset.</param>
public sealed record TimedSchedule(DateTime LocalStart, DateTime LocalEnd, string TimeZoneId, TimeSpan? StartOffset, TimeSpan? EndOffset) : CalendarSchedule;

/// <summary>Contains user-approved task input; completion timestamps are assigned by the durable store.</summary>
/// <param name="Id">Stable task identity.</param>
/// <param name="Title">Required title up to 200 UTF-16 units.</param>
/// <param name="Notes">Plain notes up to 10,000 UTF-16 units.</param>
/// <param name="Priority">Explicit priority.</param>
/// <param name="DueDate">Optional date-only deadline.</param>
/// <param name="State">Requested open or completed state.</param>
public sealed record PersonalTaskDraft(Guid Id, string Title, string Notes, TaskPriority Priority, DateOnly? DueDate, PersonalTaskState State);

/// <summary>Contains user-approved calendar input without a cloud account or implied time-zone adjustment.</summary>
/// <param name="Id">Stable event identity.</param>
/// <param name="Title">Required title up to 200 UTF-16 units.</param>
/// <param name="Notes">Plain notes up to 10,000 UTF-16 units.</param>
/// <param name="Schedule">Explicit all-day or timed interval.</param>
public sealed record PersonalCalendarDraft(Guid Id, string Title, string Notes, CalendarSchedule Schedule);

/// <summary>Contains exam input and a separate opt-in for including recognized grades in indicative averages.</summary>
/// <param name="Id">Stable exam identity.</param>
/// <param name="Title">Required exam title up to 200 UTF-16 units.</param>
/// <param name="Notes">Plain notes up to 10,000 UTF-16 units.</param>
/// <param name="Credits">Explicit positive decimal CFU.</param>
/// <param name="Outcome">Explicit planned, passed, pass/fail, recognized or failed outcome.</param>
/// <param name="ExamDate">Optional calendar date.</param>
/// <param name="Grade">An explicit grade from 18 through 30 where the outcome allows it.</param>
/// <param name="Honors">True only for an explicitly supplied grade of 30.</param>
/// <param name="IncludeRecognizedInAverage">Explicit recognized-grade opt-in; defaults to false.</param>
public sealed record PersonalExamDraft(Guid Id, string Title, string Notes, decimal Credits, ExamOutcome Outcome, DateOnly? ExamDate, int? Grade, bool Honors, bool IncludeRecognizedInAverage = false);

/// <summary>Contains one immutable persisted task snapshot.</summary>
/// <param name="Id">Stable local identity.</param>
/// <param name="FormatVersion">Exact persisted format version.</param>
/// <param name="Version">Current compare-and-swap version.</param>
/// <param name="IsTrashed">Reversible trash marker.</param>
/// <param name="UpdatedAtUtc">UTC time of the committed revision.</param>
/// <param name="Title">User-authored title.</param>
/// <param name="Notes">User-authored notes.</param>
/// <param name="Priority">Explicit priority.</param>
/// <param name="DueDate">Optional stable date-only deadline.</param>
/// <param name="State">Current task state.</param>
/// <param name="CompletedAtUtc">Current completion time, cleared on reopening while history remains.</param>
public sealed record PersonalTask(Guid Id, int FormatVersion, long Version, bool IsTrashed, DateTimeOffset UpdatedAtUtc, string Title, string Notes, TaskPriority Priority, DateOnly? DueDate, PersonalTaskState State, DateTimeOffset? CompletedAtUtc) : IPersonalItem;

/// <summary>Contains one immutable persisted calendar snapshot with explicitly computed UTC instants for timed events.</summary>
/// <param name="Id">Stable local identity.</param>
/// <param name="FormatVersion">Exact persisted format version.</param>
/// <param name="Version">Current compare-and-swap version.</param>
/// <param name="IsTrashed">Reversible trash marker.</param>
/// <param name="UpdatedAtUtc">UTC time of the committed revision.</param>
/// <param name="Title">User-authored title.</param>
/// <param name="Notes">User-authored notes.</param>
/// <param name="Schedule">Original local dates/times and resolved offsets.</param>
/// <param name="StartUtc">Computed UTC start for timed events; absent for all-day events.</param>
/// <param name="EndUtc">Computed UTC end for timed events; absent for all-day events.</param>
public sealed record PersonalCalendarEvent(Guid Id, int FormatVersion, long Version, bool IsTrashed, DateTimeOffset UpdatedAtUtc, string Title, string Notes, CalendarSchedule Schedule, DateTimeOffset? StartUtc, DateTimeOffset? EndUtc) : IPersonalItem;

/// <summary>Contains one immutable exam snapshot; its inclusion flag is stored rather than inferred by the summary.</summary>
/// <param name="Id">Stable local identity.</param>
/// <param name="FormatVersion">Exact persisted format version.</param>
/// <param name="Version">Current compare-and-swap version.</param>
/// <param name="IsTrashed">Reversible trash marker.</param>
/// <param name="UpdatedAtUtc">UTC time of the committed revision.</param>
/// <param name="Title">User-authored exam title.</param>
/// <param name="Notes">User-authored notes.</param>
/// <param name="Credits">Explicit positive CFU.</param>
/// <param name="Outcome">Explicit outcome.</param>
/// <param name="ExamDate">Optional calendar date.</param>
/// <param name="Grade">Optional explicit numeric grade.</param>
/// <param name="Honors">Explicit honors marker.</param>
/// <param name="IncludeInAverage">True for passed graded exams and explicitly opted-in recognized graded exams.</param>
public sealed record PersonalExam(Guid Id, int FormatVersion, long Version, bool IsTrashed, DateTimeOffset UpdatedAtUtc, string Title, string Notes, decimal Credits, ExamOutcome Outcome, DateOnly? ExamDate, int? Grade, bool Honors, bool IncludeInAverage) : IPersonalItem;

/// <summary>Exposes the complete immutable local snapshot retained by every successful write.</summary>
/// <param name="ItemId">Original item identity.</param>
/// <param name="Kind">Personal record kind.</param>
/// <param name="Version">Revision version.</param>
/// <param name="PayloadJson">Strict versioned snapshot JSON, containing personal data.</param>
/// <param name="RecordedAtUtc">UTC revision timestamp.</param>
public sealed record PersonalRevision(Guid ItemId, PersonalItemKind Kind, long Version, string PayloadJson, DateTimeOffset RecordedAtUtc);

/// <summary>Preserves each committed completion or reopening independently of the current state.</summary>
/// <param name="TaskId">Original task identity.</param>
/// <param name="Version">Version that committed this transition.</param>
/// <param name="Kind">Completion or reopening.</param>
/// <param name="OccurredAtUtc">Actual UTC transition timestamp.</param>
public sealed record TaskTransition(Guid TaskId, long Version, TaskTransitionKind Kind, DateTimeOffset OccurredAtUtc);

/// <summary>Contains indicative credit-weighted results without institution-specific certification or early rounding.</summary>
/// <param name="EarnedCredits">CFU from active passed, pass/fail and recognized records.</param>
/// <param name="GradedCredits">CFU of explicitly included active graded records.</param>
/// <param name="WeightedGradeTotal">Sum of each included grade multiplied by its CFU.</param>
/// <param name="WeightedAverage">Unrounded decimal ratio, or null when the graded denominator is zero.</param>
public sealed record ExamSummary(decimal EarnedCredits, decimal GradedCredits, decimal WeightedGradeTotal, decimal? WeightedAverage);
