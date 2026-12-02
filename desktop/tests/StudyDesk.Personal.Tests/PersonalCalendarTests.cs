using System.Text.Json;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Personal.Tests;

/// <summary>Checks actual Rome daylight-saving rules and date-only persistence without changing machine time-zone settings.</summary>
public sealed class PersonalCalendarTests
{
    /// <summary>Both installed IANA and Windows zone identities reject gaps and require real offsets for overlapping times.</summary>
    [Theory]
    [InlineData("Europe/Rome")]
    [InlineData("W. Europe Standard Time")]
    public async Task RomeGapAndOverlapRequireExplicitValidWallClockDecisions(string zone)
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        PersonalCalendarDraft draft = new(Guid.NewGuid(), "Synthetic timed event", "",
            new TimedSchedule(Local(2026, 3, 29, 2, 15), Local(2026, 3, 29, 3, 15), zone, null, null));
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveEventAsync(draft, 0));
        TimedSchedule overlap = new(Local(2026, 10, 25, 2, 15), Local(2026, 10, 25, 2, 45), zone, null, null);
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveEventAsync(draft with { Schedule = overlap }, 0));
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveEventAsync(draft with { Schedule = overlap with { StartOffset = TimeSpan.Zero, EndOffset = TimeSpan.FromHours(1) } }, 0));
        PersonalCalendarEvent saved = await store.SaveEventAsync(draft with { Schedule = overlap with { StartOffset = TimeSpan.FromHours(2), EndOffset = TimeSpan.FromHours(1) } }, 0);
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 0, 15, 0, TimeSpan.Zero), saved.StartUtc);
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 1, 45, 0, TimeSpan.Zero), saved.EndUtc);
        Assert.Equal(TimeSpan.FromMinutes(90), saved.EndUtc - saved.StartUtc);
        using PersonalStudyStore restarted = fixture.Open();
        Assert.Equal(saved, await restarted.GetEventAsync(saved.Id));
    }

    /// <summary>UTC/local-kind input, reversed intervals and offsets that disagree with the actual zone are rejected.</summary>
    [Fact]
    public async Task InvalidIntervalsAndNonambiguousOffsetGuessesAreNeverAutomaticallyMoved()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        TimedSchedule valid = new(Local(2026, 1, 15, 10, 0), Local(2026, 1, 15, 11, 0), "Europe/Rome", null, null);
        PersonalCalendarDraft draft = new(Guid.NewGuid(), "Synthetic timed event", "", valid);
        CalendarSchedule[] invalid =
        [
            valid with { LocalStart = DateTime.SpecifyKind(valid.LocalStart, DateTimeKind.Utc) },
            valid with { LocalEnd = valid.LocalStart },
            valid with { StartOffset = TimeSpan.FromHours(2) },
            valid with { TimeZoneId = "Unknown/Zone" },
            new AllDaySchedule(new(2026, 1, 15), new(2026, 1, 15)),
            new AllDaySchedule(new(2026, 1, 15), new(2026, 1, 14)),
            new TimedSchedule(Local(2026, 10, 25, 2, 15), Local(2026, 10, 25, 2, 45), "Europe/Rome", TimeSpan.FromHours(1), TimeSpan.FromHours(2)),
        ];
        foreach (CalendarSchedule schedule in invalid)
        { await Assert.ThrowsAsync<ArgumentException>(() => store.SaveEventAsync(draft with { Schedule = schedule }, 0)); }
        Assert.Empty(await store.GetEventsAsync(true));
        PersonalCalendarEvent saved = await store.SaveEventAsync(draft, 0);
        TimedSchedule actual = Assert.IsType<TimedSchedule>(saved.Schedule);
        Assert.Equal(valid.LocalStart, actual.LocalStart);
        Assert.Equal(TimeSpan.FromHours(1), actual.StartOffset);
    }

    /// <summary>All-day boundaries and task deadlines remain exact calendar dates across DST and leap-day boundaries.</summary>
    [Fact]
    public async Task DateOnlyFieldsRetainTheirExactDatesWithoutUtcOrTimeZoneConversion()
    {
        using PersonalFixture fixture = new();
        Guid taskId = Guid.NewGuid();
        Guid eventId = Guid.NewGuid();
        AllDaySchedule dates = new(new(2028, 2, 29), new(2028, 3, 1));
        DateOnly due = new(2026, 3, 29);
        using (PersonalStudyStore store = fixture.Open())
        {
            await store.SaveTaskAsync(new(taskId, "Synthetic task", "", TaskPriority.None, due, PersonalTaskState.Open), 0);
            PersonalCalendarEvent saved = await store.SaveEventAsync(new(eventId, "Synthetic all-day event", "", dates), 0);
            Assert.Null(saved.StartUtc);
            Assert.Null(saved.EndUtc);
        }
        using PersonalStudyStore restarted = fixture.Open();
        Assert.Equal(due, (await restarted.GetTaskAsync(taskId))!.DueDate);
        Assert.Equal(dates, (await restarted.GetEventAsync(eventId))!.Schedule);
        using JsonDocument revision = JsonDocument.Parse(Assert.Single(await restarted.GetRevisionsAsync(taskId)).PayloadJson);
        Assert.Equal("2026-03-29", revision.RootElement.GetProperty("dueDate").GetString());
    }

    /// <summary>Previously committed instants stay readable when a former zone is unavailable; new saves still require installed rules.</summary>
    [Fact]
    public async Task StoredOffsetsAndUtcAreNeverRecomputedFromLaterSystemRules()
    {
        using PersonalFixture fixture = new();
        PersonalCalendarEvent original;
        using (PersonalStudyStore store = fixture.Open())
        {
            original = await store.SaveEventAsync(new(Guid.NewGuid(), "Synthetic timed event", "",
                new TimedSchedule(Local(2026, 1, 15, 10, 0), Local(2026, 1, 15, 11, 0), "Europe/Rome", null, null)), 0);
        }
        await fixture.SqlAsync("UPDATE personal_items SET payload=json_set(payload,'$.schedule.timeZoneId','Legacy/Unavailable');");
        using PersonalStudyStore restarted = fixture.Open();
        PersonalCalendarEvent retained = (await restarted.GetEventAsync(original.Id))!;
        Assert.Equal(original.StartUtc, retained.StartUtc);
        Assert.Equal(original.EndUtc, retained.EndUtc);
        TimedSchedule schedule = Assert.IsType<TimedSchedule>(retained.Schedule);
        Assert.Equal("Legacy/Unavailable", schedule.TimeZoneId);
        await Assert.ThrowsAsync<ArgumentException>(() => restarted.SaveEventAsync(new(retained.Id, retained.Title, retained.Notes, schedule), retained.Version));
    }

    /// <summary>All-day end dates remain exclusive in every display zone, and timed events use the explicitly selected display zone.</summary>
    [Fact]
    public async Task CalendarDateQueriesRespectExclusiveEndsAndExplicitDisplayZones()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        PersonalCalendarEvent allDay = await store.SaveEventAsync(new(Guid.NewGuid(), "Synthetic all-day", "",
            new AllDaySchedule(new(2026, 1, 15), new(2026, 1, 16))), 0);
        PersonalCalendarEvent timed = await store.SaveEventAsync(new(Guid.NewGuid(), "Synthetic midnight event", "",
            new TimedSchedule(Local(2026, 1, 15, 0, 30), Local(2026, 1, 15, 1, 0), "Europe/Rome", null, null)), 0);
        IReadOnlyList<PersonalCalendarEvent> items = await store.GetEventsAsync();
        Assert.Equal(timed, Assert.Single(PersonalQueries.EventsOnDate(items, new(2026, 1, 14), TimeZoneInfo.Utc)));
        Assert.Equal(allDay, Assert.Single(PersonalQueries.EventsOnDate(items, new(2026, 1, 15), TimeZoneInfo.Utc)));
        Assert.Empty(PersonalQueries.EventsOnDate(items, new(2026, 1, 16), TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles")));
        Assert.Equal(2, PersonalQueries.EventsOnDate(items, new(2026, 1, 15), TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome")).Count);
    }

    /// <summary>Creates an explicit unspecified wall-clock value.</summary>
    private static DateTime Local(int year, int month, int day, int hour, int minute) => new(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
}
