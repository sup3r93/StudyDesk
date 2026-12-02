using StudyDesk.Contracts;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.PersonalSync;

/// <summary>Checks actual whole-record comparison text with packaged resources without constructing native controls.</summary>
public sealed class PersonalSyncPresentationTests
{
    /// <summary>Formats decimal credits in the chosen catalog while retaining explicit recognized-grade inclusion and user text.</summary>
    [Theory]
    [InlineData("it", "6,5")]
    [InlineData("en", "6.5")]
    public void ExamComparisonPreservesExplicitFactsAndUsesTheSelectedCulture(string language, string formattedCredits)
    {
        LocalizationService text = new(language);
        PersonalExam exam = new(Guid.NewGuid(), 1, 8, false, new(2032, 3, 4, 5, 6, 7, TimeSpan.Zero),
            "Synthetic Ω {0}", "Original notes <literal> 🩺", 6.5m, ExamOutcome.Recognized, new(2032, 7, 8), 24, false, false);
        IPersonalItem source = PersonalSnapshotCodec.Decode(PersonalItemKind.Exam, PersonalSnapshotCodec.Encode(exam));
        string display = PersonalSyncPresentation.RecordText(source, text);
        Assert.Contains(formattedCredits, display, StringComparison.Ordinal);
        Assert.Contains(text["personal.outcome.Recognized"], display, StringComparison.Ordinal);
        Assert.Contains(text["personal.outAverage"], display, StringComparison.Ordinal);
        Assert.Contains(exam.Title, display, StringComparison.Ordinal);
        Assert.Contains(exam.Notes, display, StringComparison.Ordinal);
        Assert.DoesNotContain("[personalSync.", display, StringComparison.Ordinal);
    }

    /// <summary>Shows original clocks and both overlap offsets even when the saved zone is unavailable; no edit-time resolver runs.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void CalendarComparisonDoesNotRetimeOrRequireTheSavedZone(string language)
    {
        LocalizationService text = new(language);
        TimedSchedule schedule = new(new(2026, 10, 25, 2, 30, 0, DateTimeKind.Unspecified), new(2026, 10, 25, 2, 45, 0, DateTimeKind.Unspecified),
            "Unavailable/StudyDesk_Synthetic_Zone", TimeSpan.FromHours(2), TimeSpan.FromHours(1));
        PersonalCalendarEvent calendar = new(Guid.NewGuid(), 1, 4, false, new(2032, 3, 4, 5, 6, 7, TimeSpan.Zero), "Synthetic original event", "Exact notes", schedule,
            new(2026, 10, 25, 0, 30, 0, TimeSpan.Zero), new(2026, 10, 25, 1, 45, 0, TimeSpan.Zero));
        IPersonalItem source = PersonalSnapshotCodec.Decode(PersonalItemKind.CalendarEvent, PersonalSnapshotCodec.Encode(calendar));
        string display = PersonalSyncPresentation.RecordText(source, text);
        Assert.Contains(schedule.TimeZoneId, display, StringComparison.Ordinal);
        Assert.Contains("UTC+02:00", display, StringComparison.Ordinal);
        Assert.Contains("UTC+01:00", display, StringComparison.Ordinal);
        Assert.Contains("2026-10-25 00:30:00Z", display, StringComparison.Ordinal);
        Assert.Contains("2026-10-25 01:45:00Z", display, StringComparison.Ordinal);
        Assert.Contains(schedule.LocalStart.ToString("g", text.Culture), display, StringComparison.Ordinal);
        Assert.Equal(DateTimeKind.Unspecified, schedule.LocalStart.Kind);
    }
}
