using System.Globalization;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Personal;

/// <summary>Parses native personal forms without changing raw text, process culture or machine time-zone settings.</summary>
internal static class PersonalInput
{
    private static readonly string[] TimeFormats = ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss", "H:mm:ss.FFFFFFF", "HH:mm:ss.FFFFFFF"];

    /// <summary>Accepts the selected culture's decimal separator, never ambiguous thousands separators or exponents.</summary>
    internal static bool TryCredits(string raw, CultureInfo culture, out decimal credits) =>
        decimal.TryParse(raw, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            culture, out credits) && credits > 0;

    /// <summary>Reads a literal 24-hour wall-clock time, retaining optional seconds and subsecond precision.</summary>
    internal static bool TryTime(string raw, out TimeOnly time) => TimeOnly.TryParseExact(raw.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>Displays an exact previously saved local time rather than truncating its precision on edit.</summary>
    internal static string TimeText(DateTime local) => TimeOnly.FromDateTime(local).ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);

    /// <summary>Converts the inclusive date shown to the user only after validating both endpoints and overflow.</summary>
    internal static bool TryAllDay(DateOnly start, DateOnly inclusiveEnd, out AllDaySchedule? schedule)
    {
        schedule = null;
        if (inclusiveEnd < start || inclusiveEnd == DateOnly.MaxValue) { return false; }
        schedule = new(start, inclusiveEnd.AddDays(1));
        return true;
    }

    /// <summary>Returns real installed overlapping offsets; an unavailable zone or a gap never chooses a default.</summary>
    internal static IReadOnlyList<TimeSpan> AmbiguousOffsets(string zoneId, DateTime local)
    {
        try
        {
            TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
            return zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).OrderDescending().ToArray() : [];
        }
        catch (Exception error) when (error is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) { return []; }
    }

    /// <summary>Builds explicit local/offset input and exposes the real elapsed duration before a save is allowed.</summary>
    internal static bool TryTimed(DateOnly startDate, string startText, DateOnly endDate, string endText, string zoneId,
        TimeSpan? startChoice, TimeSpan? endChoice, out TimedSchedule? schedule, out TimeSpan duration, out string errorKey)
    {
        schedule = null;
        duration = default;
        errorKey = "personal.invalidStartTime";
        if (!TryTime(startText, out TimeOnly startTime)) { return false; }
        errorKey = "personal.invalidEndTime";
        if (!TryTime(endText, out TimeOnly endTime)) { return false; }
        DateTime start = startDate.ToDateTime(startTime, DateTimeKind.Unspecified);
        DateTime end = endDate.ToDateTime(endTime, DateTimeKind.Unspecified);
        if (end <= start) { errorKey = "personal.invalidInterval"; return false; }
        TimeZoneInfo zone;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId); }
        catch (Exception error) when (error is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        { errorKey = "personal.zoneUnavailable"; return false; }
        if (zone.IsInvalidTime(start)) { errorKey = "personal.startGap"; return false; }
        if (zone.IsInvalidTime(end)) { errorKey = "personal.endGap"; return false; }
        if (!TryOffset(zone, start, startChoice, out TimeSpan startOffset)) { errorKey = zone.IsAmbiguousTime(start) ? "personal.chooseStartOffset" : "personal.startOffsetChanged"; return false; }
        if (!TryOffset(zone, end, endChoice, out TimeSpan endOffset)) { errorKey = zone.IsAmbiguousTime(end) ? "personal.chooseEndOffset" : "personal.endOffsetChanged"; return false; }
        try
        {
            duration = new DateTimeOffset(end, endOffset).ToUniversalTime() - new DateTimeOffset(start, startOffset).ToUniversalTime();
        }
        catch (ArgumentException) { errorKey = "personal.invalidInterval"; return false; }
        if (duration <= TimeSpan.Zero) { errorKey = "personal.invalidInterval"; return false; }
        schedule = new(start, end, zoneId, startOffset, endOffset);
        errorKey = string.Empty;
        return true;
    }

    /// <summary>Checks an explicit overlap choice or a supplied saved offset against the actual current rules.</summary>
    private static bool TryOffset(TimeZoneInfo zone, DateTime local, TimeSpan? choice, out TimeSpan offset)
    {
        offset = zone.GetUtcOffset(local);
        if (zone.IsAmbiguousTime(local))
        {
            if (choice is not TimeSpan selected || !zone.GetAmbiguousTimeOffsets(local).Contains(selected)) { return false; }
            offset = selected;
            return true;
        }
        return !choice.HasValue || choice.Value == offset;
    }

    /// <summary>Names a choice by its actual local clock and UTC offset so the two overlapping instants stay distinct.</summary>
    internal static string OffsetText(string clock, TimeSpan offset) => clock + " UTC" + (offset < TimeSpan.Zero ? "−" : "+") + offset.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture);
}

/// <summary>Preserves the old route until note saving, personal initialization and data reads have all succeeded.</summary>
internal static class PersonalRouteSequence
{
    /// <summary>Rechecks lifecycle state at every asynchronous boundary before exposing a personal destination.</summary>
    internal static async Task<bool> OpenAsync(Func<bool> canContinue, Func<Task> saveNote, Func<Task> initialize, Func<Task> read, Action show)
    {
        if (!canContinue()) { return false; }
        await saveNote();
        if (!canContinue()) { return false; }
        await initialize();
        if (!canContinue()) { return false; }
        await read();
        if (!canContinue()) { return false; }
        show();
        return true;
    }
}
