using StudyDesk.Personal.Core;

namespace StudyDesk.Contracts;

/// <summary>Validates persisted personal snapshots identically on clients and servers without consulting installed time-zone rules.</summary>
public static class PersonalSnapshotValidator
{
    private const int MaximumTitleLength = 200;
    private const int MaximumNotesLength = 10_000;

    /// <summary>Rejects unknown identities, unsupported text or invalid Unicode instead of silently replacing user input.</summary>
    public static void ValidateText(Guid id, string title, string notes)
    {
        if (id == Guid.Empty) { throw new ArgumentException("A nonempty personal item identity is required.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(notes);
        if (string.IsNullOrWhiteSpace(title) || title.Length > MaximumTitleLength)
        { throw new ArgumentException("The title must contain 1 through 200 UTF-16 units.", nameof(title)); }
        if (notes.Length > MaximumNotesLength)
        { throw new ArgumentException("Notes cannot exceed 10,000 UTF-16 units.", nameof(notes)); }
        ValidateCharacters(title, false);
        ValidateCharacters(notes, true);
    }

    /// <summary>Allows plain multiline notes while rejecting control bytes and malformed surrogate pairs.</summary>
    public static void ValidateCharacters(string value, bool multiline)
    {
        for (int index = 0; index < value.Length; index++)
        {
            char character = value[index];
            if (char.IsHighSurrogate(character))
            {
                if (index + 1 >= value.Length || !char.IsLowSurrogate(value[++index]))
                { throw new ArgumentException("Personal text contains invalid Unicode.", nameof(value)); }
            }
            else if (char.IsLowSurrogate(character) || (char.IsControl(character) && !(multiline && character is '\r' or '\n' or '\t')))
            { throw new ArgumentException("Personal text contains unsupported control characters.", nameof(value)); }
        }
    }

    /// <summary>Requires an explicit valid outcome/grade combination; recognized-grade inclusion is a separate opt-in.</summary>
    public static void ValidateExam(decimal credits, ExamOutcome outcome, int? grade, bool honors, bool includeRecognized)
    {
        if (credits <= 0)
        { throw new ArgumentOutOfRangeException(nameof(credits), "CFU must be positive."); }
        if (!Enum.IsDefined(outcome)) { throw new ArgumentOutOfRangeException(nameof(outcome)); }
        if (grade.HasValue && (grade < 18 || grade > 30))
        { throw new ArgumentOutOfRangeException(nameof(grade), "A numeric grade must be between 18 and 30."); }
        bool gradedOutcome = outcome is ExamOutcome.Passed or ExamOutcome.Recognized;
        if ((!gradedOutcome && grade.HasValue) || (outcome == ExamOutcome.Passed && !grade.HasValue)
            || (honors && grade != 30) || (includeRecognized && (outcome != ExamOutcome.Recognized || !grade.HasValue)))
        { throw new ArgumentException("The grade, honors or recognized-grade inclusion does not match the exam outcome."); }
    }

    /// <summary>Preserves committed UTC/offset decisions even when installed time-zone rules later change or disappear.</summary>
    private static void ValidateStoredSchedule(PersonalCalendarEvent calendar)
    {
        if (calendar.Schedule is AllDaySchedule dates)
        {
            if (dates.EndExclusive <= dates.Start || calendar.StartUtc.HasValue || calendar.EndUtc.HasValue)
            { throw new InvalidDataException("The persisted all-day interval is invalid."); }
            return;
        }
        if (calendar.Schedule is not TimedSchedule timed || timed.LocalStart.Kind != DateTimeKind.Unspecified
            || timed.LocalEnd.Kind != DateTimeKind.Unspecified || timed.LocalEnd <= timed.LocalStart
            || string.IsNullOrWhiteSpace(timed.TimeZoneId) || timed.TimeZoneId.Length > 200 || timed.TimeZoneId.Any(char.IsControl)
            || timed.StartOffset is not TimeSpan startOffset || timed.EndOffset is not TimeSpan endOffset
            || calendar.StartUtc is not DateTimeOffset start || calendar.EndUtc is not DateTimeOffset end
            || start.Offset != TimeSpan.Zero || end.Offset != TimeSpan.Zero || end <= start
            || new DateTimeOffset(timed.LocalStart, startOffset).ToUniversalTime() != start
            || new DateTimeOffset(timed.LocalEnd, endOffset).ToUniversalTime() != end)
        { throw new InvalidDataException("The persisted timed interval does not match its explicit local times and offsets."); }
        ValidateCharacters(timed.TimeZoneId, false);
    }

    /// <summary>Rejects corrupted or future persisted snapshots instead of coercing them into the current contract.</summary>
    public static void Validate(IPersonalItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Id == Guid.Empty || item.FormatVersion != PersonalSchema.CurrentVersion || item.Version <= 0 || item.UpdatedAtUtc.Offset != TimeSpan.Zero)
        { throw new InvalidDataException("The personal snapshot metadata is unsupported or invalid."); }
        switch (item)
        {
            case PersonalTask task:
                ValidateText(task.Id, task.Title, task.Notes);
                if (!Enum.IsDefined(task.Priority) || !Enum.IsDefined(task.State)
                    || (task.State == PersonalTaskState.Completed) != task.CompletedAtUtc.HasValue
                    || (task.CompletedAtUtc.HasValue && task.CompletedAtUtc.Value.Offset != TimeSpan.Zero))
                { throw new InvalidDataException("The persisted task state is invalid."); }
                break;
            case PersonalCalendarEvent calendar:
                ValidateText(calendar.Id, calendar.Title, calendar.Notes);
                ValidateStoredSchedule(calendar);
                break;
            case PersonalExam exam:
                ValidateText(exam.Id, exam.Title, exam.Notes);
                ValidateExam(exam.Credits, exam.Outcome, exam.Grade, exam.Honors, exam.IncludeInAverage && exam.Outcome == ExamOutcome.Recognized);
                if (exam.IncludeInAverage != (exam.Outcome == ExamOutcome.Passed || (exam.Outcome == ExamOutcome.Recognized && exam.Grade.HasValue && exam.IncludeInAverage)))
                { throw new InvalidDataException("The persisted exam inclusion flag is invalid."); }
                break;
            default:
                throw new InvalidDataException("The personal record kind is unsupported.");
        }
    }
}
