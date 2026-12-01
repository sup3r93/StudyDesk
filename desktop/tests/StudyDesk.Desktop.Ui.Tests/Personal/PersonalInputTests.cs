using System.Globalization;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.Personal;

/// <summary>Checks actual native form parsing and route sequencing without creating controls, windows or Chromium.</summary>
public sealed class PersonalInputTests
{
    /// <summary>CFU use the selected decimal culture without accepting ambiguous grouping or changing the process culture.</summary>
    [Theory]
    [InlineData("it-IT", "6,5", true)]
    [InlineData("en-US", "6.5", true)]
    [InlineData("it-IT", "6.5", false)]
    [InlineData("en-US", "6,5", false)]
    [InlineData("it-IT", "1.234,5", false)]
    [InlineData("en-US", "1,234.5", false)]
    [InlineData("en-US", "1e3", false)]
    [InlineData("it-IT", "-2", false)]
    public void CreditsRespectCultureWithoutImplicitThousands(string culture, string raw, bool accepted)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        Assert.Equal(accepted, PersonalInput.TryCredits(raw, CultureInfo.GetCultureInfo(culture), out decimal value));
        if (accepted) { Assert.Equal(6.5m, value); }
        Assert.Same(previous, CultureInfo.CurrentCulture);
    }

    /// <summary>Inclusive dates translate once to exclusive storage, including a single day and the final supported boundary.</summary>
    [Fact]
    public void InclusiveAllDayInputPreservesTheUserSpanAndRejectsOverflow()
    {
        Assert.True(PersonalInput.TryAllDay(new(2026, 6, 10), new(2026, 6, 12), out AllDaySchedule? threeDays));
        Assert.Equal(new AllDaySchedule(new(2026, 6, 10), new(2026, 6, 13)), threeDays);
        Assert.True(PersonalInput.TryAllDay(new(2026, 6, 10), new(2026, 6, 10), out AllDaySchedule? oneDay));
        Assert.Equal(new DateOnly(2026, 6, 11), oneDay!.EndExclusive);
        Assert.False(PersonalInput.TryAllDay(new(2026, 6, 12), new(2026, 6, 10), out _));
        Assert.False(PersonalInput.TryAllDay(DateOnly.MaxValue, DateOnly.MaxValue, out _));
    }

    /// <summary>Opening and resaving a clock field cannot silently discard stored seconds or fractional ticks.</summary>
    [Fact]
    public void SavedClockPrecisionRoundtripsAndInvalidClockTextRemainsRejected()
    {
        DateTime local = new DateTime(2026, 1, 1, 9, 15, 30, DateTimeKind.Unspecified).AddTicks(1234567);
        string text = PersonalInput.TimeText(local);
        Assert.True(PersonalInput.TryTime(text, out TimeOnly parsed));
        Assert.Equal(TimeOnly.FromDateTime(local), parsed);
        Assert.False(PersonalInput.TryTime("25:00", out _));
        Assert.False(PersonalInput.TryTime("9 PM", out _));
    }

    /// <summary>Start and end overlaps are separate explicit decisions and expose real elapsed time rather than wall-clock subtraction.</summary>
    [Fact]
    public void RomeOverlapRequiresBothChoicesAndShowsNinetyRealMinutes()
    {
        DateOnly date = new(2026, 10, 25);
        Assert.Equal(2, PersonalInput.AmbiguousOffsets("Europe/Rome", date.ToDateTime(new(2, 15))).Count);
        Assert.False(PersonalInput.TryTimed(date, "02:15", date, "02:45", "Europe/Rome", null, null, out _, out _, out string missingStart));
        Assert.Equal("personal.chooseStartOffset", missingStart);
        Assert.False(PersonalInput.TryTimed(date, "02:15", date, "02:45", "Europe/Rome", TimeSpan.FromHours(2), null, out _, out _, out string missingEnd));
        Assert.Equal("personal.chooseEndOffset", missingEnd);
        Assert.True(PersonalInput.TryTimed(date, "02:15", date, "02:45", "Europe/Rome", TimeSpan.FromHours(2), TimeSpan.FromHours(1), out TimedSchedule? schedule, out TimeSpan duration, out _));
        Assert.Equal(TimeSpan.FromMinutes(90), duration);
        Assert.Equal(DateTimeKind.Unspecified, schedule!.LocalStart.Kind);
        Assert.Contains("UTC+02:00", PersonalInput.OffsetText("02:15", TimeSpan.FromHours(2)), StringComparison.Ordinal);
        Assert.Contains("UTC+01:00", PersonalInput.OffsetText("02:45", TimeSpan.FromHours(1)), StringComparison.Ordinal);
    }

    /// <summary>Gap, unavailable-zone and malformed-time errors identify the field while leaving the original strings unmodified.</summary>
    [Fact]
    public void TimedValidationReportsPreciseCorrectableErrorsWithoutMovingClockInput()
    {
        DateOnly gap = new(2026, 3, 29);
        string start = "02:15";
        Assert.False(PersonalInput.TryTimed(gap, start, gap, "03:15", "Europe/Rome", null, null, out _, out _, out string startGap));
        Assert.Equal("personal.startGap", startGap);
        Assert.Equal("02:15", start);
        Assert.False(PersonalInput.TryTimed(gap, "01:15", gap, "02:15", "Europe/Rome", null, null, out _, out _, out string endGap));
        Assert.Equal("personal.endGap", endGap);
        Assert.False(PersonalInput.TryTimed(gap, "bad", gap, "03:15", "Europe/Rome", null, null, out _, out _, out string malformed));
        Assert.Equal("personal.invalidStartTime", malformed);
        Assert.False(PersonalInput.TryTimed(gap, "01:15", gap, "03:15", "Unavailable/Original", null, null, out _, out _, out string zone));
        Assert.Equal("personal.zoneUnavailable", zone);
        DateOnly ordinary = new(2026, 1, 15);
        Assert.False(PersonalInput.TryTimed(ordinary, "10:00", ordinary, "11:00", "Europe/Rome", TimeSpan.FromHours(2), null, out _, out _, out string offsetChanged));
        Assert.Equal("personal.startOffsetChanged", offsetChanged);
    }

    /// <summary>The actual note save task must finish before personal initialization, reads or route changes can start.</summary>
    [Fact]
    public async Task NavigationWaitsForTheActualNoteSaveBeforeInitializingPersonalStorage()
    {
        List<string> steps = [];
        TaskCompletionSource saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task operation = PersonalRouteSequence.OpenAsync(() => true,
            () => { steps.Add("save"); return saved.Task; },
            () => { steps.Add("initialize"); return Task.CompletedTask; },
            () => { steps.Add("read"); return Task.CompletedTask; },
            () => steps.Add("show"));
        Assert.Equal("save", Assert.Single(steps));
        Assert.False(operation.IsCompleted);
        saved.SetResult();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Collection(steps, step => Assert.Equal("save", step), step => Assert.Equal("initialize", step), step => Assert.Equal("read", step), step => Assert.Equal("show", step));
    }

    /// <summary>Failed note saves and personal initialization never expose or reset another route.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedSaveOrInitializationPreservesThePreviousRoute(bool failSave)
    {
        bool shown = false;
        int initialized = 0;
        await Assert.ThrowsAsync<System.IO.InvalidDataException>(() => PersonalRouteSequence.OpenAsync(() => true,
            () => failSave ? throw new System.IO.InvalidDataException("Synthetic note failure.") : Task.CompletedTask,
            () => { initialized++; throw new System.IO.InvalidDataException("Synthetic personal format failure."); },
            () => throw new Xunit.Sdk.XunitException("A failed initialization cannot read personal data."),
            () => shown = true));
        Assert.False(shown);
        Assert.Equal(failSave ? 0 : 1, initialized);
    }

    /// <summary>A close/dispose boundary after the asynchronous note save prevents late initialization or route mutation.</summary>
    [Fact]
    public async Task LifecycleChangeAfterSavingCannotContinueNavigation()
    {
        bool alive = true;
        bool shown = await PersonalRouteSequence.OpenAsync(() => alive,
            () => { alive = false; return Task.CompletedTask; },
            () => throw new Xunit.Sdk.XunitException("A closed owner cannot initialize personal storage."),
            () => Task.CompletedTask, () => throw new Xunit.Sdk.XunitException("A closed owner cannot change route."));
        Assert.False(shown);
    }

    /// <summary>Month-end intersection includes events starting earlier while an exclusive midnight end remains excluded.</summary>
    [Fact]
    public void CalendarQueryCrossesMonthBoundariesWithoutConvertingAllDayDates()
    {
        DateTimeOffset updated = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        PersonalCalendarEvent span = new(Guid.NewGuid(), 1, 1, false, updated, "Synthetic span", "", new AllDaySchedule(new(2026, 1, 31), new(2026, 2, 2)), null, null);
        Assert.Single(PersonalQueries.EventsOnDate([span], new(2026, 2, 1), TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles")));
        Assert.Empty(PersonalQueries.EventsOnDate([span], new(2026, 2, 2), TimeZoneInfo.Utc));
    }

    /// <summary>Every typed personal enum and destination has real bilingual captions rather than a technical fallback marker.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void PersonalCaptionsCoverEveryTypedOption(string language)
    {
        LocalizationService text = new(language);
        Assert.DoesNotContain("[", text["calendar.previous"], StringComparison.Ordinal);
        Assert.DoesNotContain("[", text["calendar.next"], StringComparison.Ordinal);
        foreach (TaskPriority value in Enum.GetValues<TaskPriority>()) { Assert.DoesNotContain("[", text["personal.priority." + value], StringComparison.Ordinal); }
        foreach (ExamOutcome value in Enum.GetValues<ExamOutcome>()) { Assert.DoesNotContain("[", text["personal.outcome." + value], StringComparison.Ordinal); }
        foreach (PersonalSection value in Enum.GetValues<PersonalSection>())
        {
            Assert.DoesNotContain("[", text["personal.nav." + value], StringComparison.Ordinal);
            Assert.DoesNotContain("[", text["personal.search." + value], StringComparison.Ordinal);
        }
    }
}
