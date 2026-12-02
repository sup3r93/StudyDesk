using StudyDesk.Contracts;

namespace StudyDesk.Personal.Core;

/// <summary>Resolves user-edited schedules locally and delegates shared personal validation to the persisted contract.</summary>
internal static class PersonalRules
{
    /// <summary>Resolves actual installed rules; ambiguous wall-clock times require an explicitly matching offset.</summary>
    internal static (CalendarSchedule Schedule, DateTimeOffset? StartUtc, DateTimeOffset? EndUtc) ResolveSchedule(CalendarSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (schedule is AllDaySchedule dates)
        {
            if (dates.EndExclusive <= dates.Start)
            { throw new ArgumentException("An all-day event must end after its start date.", nameof(schedule)); }
            return (dates, null, null);
        }
        if (schedule is not TimedSchedule timed || timed.LocalStart.Kind != DateTimeKind.Unspecified
            || timed.LocalEnd.Kind != DateTimeKind.Unspecified || timed.LocalEnd <= timed.LocalStart)
        { throw new ArgumentException("Timed events require increasing unspecified local date/time values.", nameof(schedule)); }
        if (string.IsNullOrWhiteSpace(timed.TimeZoneId) || timed.TimeZoneId.Length > 200 || timed.TimeZoneId.Any(char.IsControl))
        { throw new ArgumentException("A bounded system time-zone identifier is required.", nameof(schedule)); }
        ValidateCharacters(timed.TimeZoneId, false);
        TimeZoneInfo zone;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(timed.TimeZoneId); }
        catch (Exception error) when (error is TimeZoneNotFoundException or InvalidTimeZoneException)
        { throw new ArgumentException("The selected system time zone is unavailable.", nameof(schedule), error); }
        TimeSpan startOffset = ResolveOffset(zone, timed.LocalStart, timed.StartOffset);
        TimeSpan endOffset = ResolveOffset(zone, timed.LocalEnd, timed.EndOffset);
        DateTimeOffset start = new DateTimeOffset(timed.LocalStart, startOffset).ToUniversalTime();
        DateTimeOffset end = new DateTimeOffset(timed.LocalEnd, endOffset).ToUniversalTime();
        if (end <= start)
        { throw new ArgumentException("A timed event must end after its start instant.", nameof(schedule)); }
        return (timed with { StartOffset = startOffset, EndOffset = endOffset }, start, end);
    }

    /// <summary>Rejects daylight-saving gaps and offset guesses instead of moving a wall-clock time automatically.</summary>
    private static TimeSpan ResolveOffset(TimeZoneInfo zone, DateTime local, TimeSpan? supplied)
    {
        if (zone.IsInvalidTime(local))
        { throw new ArgumentException("The local time falls in a daylight-saving gap.", nameof(local)); }
        if (zone.IsAmbiguousTime(local))
        {
            if (supplied is not TimeSpan selected || !zone.GetAmbiguousTimeOffsets(local).Contains(selected))
            { throw new ArgumentException("An ambiguous local time requires one of its actual UTC offsets.", nameof(supplied)); }
            return selected;
        }
        TimeSpan actual = zone.GetUtcOffset(local);
        if (supplied.HasValue && supplied != actual)
        { throw new ArgumentException("The explicit UTC offset does not match the system time-zone rules.", nameof(supplied)); }
        return actual;
    }

    internal static void ValidateText(Guid id, string title, string notes) => PersonalSnapshotValidator.ValidateText(id, title, notes);
    private static void ValidateCharacters(string value, bool multiline) => PersonalSnapshotValidator.ValidateCharacters(value, multiline);
    internal static void ValidateExam(decimal credits, ExamOutcome outcome, int? grade, bool honors, bool includeRecognized) =>
        PersonalSnapshotValidator.ValidateExam(credits, outcome, grade, honors, includeRecognized);
    internal static void ValidateSnapshot(IPersonalItem item) => PersonalSnapshotValidator.Validate(item);
}
