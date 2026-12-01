namespace StudyDesk.Personal.Core;

/// <summary>Defines task ordering separately from persisted task state.</summary>
public enum PersonalTaskOrder
{
    /// <summary>Nearest due date first; undated tasks come last.</summary>
    DueDate,
    /// <summary>Highest explicitly selected priority first.</summary>
    Priority,
    /// <summary>Ordinal case-insensitive user title order.</summary>
    Title,
    /// <summary>Most recently changed task first.</summary>
    Updated,
}

/// <summary>Computes personal views without changing records or inventing institutional rules.</summary>
public static class PersonalQueries
{
    /// <summary>Filters actual latest task snapshots without saving filter/order choices into the model.</summary>
    public static IReadOnlyList<PersonalTask> Tasks(IReadOnlyList<PersonalTask> tasks, PersonalTaskState? state = null,
        bool trashed = false, DateOnly? dueOnOrBefore = null, string query = "", PersonalTaskOrder order = PersonalTaskOrder.DueDate)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(query);
        if (query.Length > 200 || !Enum.IsDefined(order) || (state.HasValue && !Enum.IsDefined(state.Value)))
        { throw new ArgumentException("The personal task filter is unsupported."); }
        IEnumerable<PersonalTask> selected = tasks.GroupBy(task => task.Id)
            .Select(group => group.OrderByDescending(task => task.Version).First())
            .Where(task => task.IsTrashed == trashed && (!state.HasValue || task.State == state)
                && (!dueOnOrBefore.HasValue || (task.DueDate.HasValue && task.DueDate <= dueOnOrBefore))
                && (task.Title.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) || task.Notes.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)));
        IOrderedEnumerable<PersonalTask> sorted = order switch
        {
            PersonalTaskOrder.DueDate => selected.OrderBy(task => !task.DueDate.HasValue).ThenBy(task => task.DueDate),
            PersonalTaskOrder.Priority => selected.OrderByDescending(task => task.Priority),
            PersonalTaskOrder.Title => selected.OrderBy(task => task.Title, StringComparer.OrdinalIgnoreCase),
            PersonalTaskOrder.Updated => selected.OrderByDescending(task => task.UpdatedAtUtc),
            _ => throw new ArgumentOutOfRangeException(nameof(order)),
        };
        return sorted.ThenBy(task => task.Id).ToArray();
    }

    /// <summary>Finds events on an explicit display-zone date; all-day spans remain date-only and exclude their end date.</summary>
    public static IReadOnlyList<PersonalCalendarEvent> EventsOnDate(IReadOnlyList<PersonalCalendarEvent> events, DateOnly date,
        TimeZoneInfo displayZone, bool trashed = false)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(displayZone);
        return events.GroupBy(item => item.Id).Select(group => group.OrderByDescending(item => item.Version).First())
            .Where(item => item.IsTrashed == trashed && FallsOnDate(item, date, displayZone))
            .OrderBy(item => item.Schedule is AllDaySchedule ? 0 : 1).ThenBy(item => item.StartUtc)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id).ToArray();
    }

    /// <summary>Tests overlap without constructing a midnight that might itself be invalid or ambiguous.</summary>
    private static bool FallsOnDate(PersonalCalendarEvent item, DateOnly date, TimeZoneInfo displayZone)
    {
        PersonalRules.ValidateSnapshot(item);
        if (item.Schedule is AllDaySchedule dates) { return dates.Start <= date && date < dates.EndExclusive; }
        DateTimeOffset start = TimeZoneInfo.ConvertTime(item.StartUtc!.Value, displayZone);
        DateTimeOffset end = TimeZoneInfo.ConvertTime(item.EndUtc!.Value, displayZone);
        DateOnly first = DateOnly.FromDateTime(start.DateTime);
        DateOnly last = DateOnly.FromDateTime(end.DateTime);
        return first <= date && (date < last || (date == last && end.TimeOfDay != TimeSpan.Zero));
    }

    /// <summary>Recalculates indicative earned CFU and the unrounded weighted ratio from current active records.</summary>
    public static ExamSummary Exams(IReadOnlyList<PersonalExam> exams)
    {
        ArgumentNullException.ThrowIfNull(exams);
        decimal earned = 0, denominator = 0, numerator = 0;
        foreach (PersonalExam exam in exams.GroupBy(exam => exam.Id).Select(group => group.OrderByDescending(exam => exam.Version).First()).Where(exam => !exam.IsTrashed))
        {
            PersonalRules.ValidateSnapshot(exam);
            if (exam.Outcome is ExamOutcome.Passed or ExamOutcome.PassFail or ExamOutcome.Recognized)
            { earned = checked(earned + exam.Credits); }
            if (exam.IncludeInAverage && exam.Grade is int grade)
            {
                denominator = checked(denominator + exam.Credits);
                numerator = checked(numerator + grade * exam.Credits);
            }
        }
        return new(earned, denominator, numerator, denominator == 0 ? null : numerator / denominator);
    }
}
