using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Personal.Tests;

/// <summary>Checks credit-weighted calculations against durable edits/trash and validates explicit outcome combinations.</summary>
public sealed class PersonalExamAndQueryTests
{
    /// <summary>Different CFU, ungraded outcomes and explicit recognized-grade inclusion recalculate after edits and trash changes.</summary>
    [Fact]
    public async Task IndicativeAverageAndEarnedCreditsAlwaysFollowCurrentActiveData()
    {
        using PersonalFixture fixture = new();
        PersonalExamDraft a = Exam("Synthetic A", 1.5m, ExamOutcome.Passed, 18);
        PersonalExamDraft b = Exam("Synthetic B", 3.5m, ExamOutcome.Passed, 30) with { Honors = true };
        PersonalExamDraft recognized = Exam("Synthetic recognition", 2m, ExamOutcome.Recognized, 24);
        using (PersonalStudyStore store = fixture.Open())
        {
            await store.SaveExamAsync(a, 0);
            await store.SaveExamAsync(b, 0);
            await store.SaveExamAsync(Exam("Synthetic pass/fail", 2m, ExamOutcome.PassFail), 0);
            await store.SaveExamAsync(Exam("Synthetic ungraded recognition", 4m, ExamOutcome.Recognized), 0);
            PersonalExam recognizedSaved = await store.SaveExamAsync(recognized, 0);
            Assert.False(recognizedSaved.IncludeInAverage);
            await store.SaveExamAsync(Exam("Synthetic planned", 10m, ExamOutcome.Planned), 0);
            await store.SaveExamAsync(Exam("Synthetic failed", 8m, ExamOutcome.Failed), 0);
            ExamSummary first = await store.GetExamSummaryAsync();
            Assert.Equal(new ExamSummary(13m, 5m, 132m, 26.4m), first);
            await store.SaveExamAsync(b with { Grade = 29, Honors = false }, 1);
            Assert.Equal(25.7m, (await store.GetExamSummaryAsync()).WeightedAverage);
            PersonalExam trashed = await store.SetExamTrashAsync(a.Id, true, 1);
            ExamSummary withoutA = await store.GetExamSummaryAsync();
            Assert.Equal(11.5m, withoutA.EarnedCredits);
            Assert.Equal(29m, withoutA.WeightedAverage);
            await store.SetExamTrashAsync(a.Id, false, trashed.Version);
            await store.SaveExamAsync(recognized with { IncludeRecognizedInAverage = true }, recognizedSaved.Version);
        }
        using PersonalStudyStore restarted = fixture.Open();
        ExamSummary final = await restarted.GetExamSummaryAsync();
        Assert.Equal(13m, final.EarnedCredits);
        Assert.Equal(7m, final.GradedCredits);
        Assert.Equal(176.5m, final.WeightedGradeTotal);
        Assert.Equal(176.5m / 7m, final.WeightedAverage);
    }

    /// <summary>Ungraded earned credits never fabricate a zero grade or a numeric average with an empty denominator.</summary>
    [Fact]
    public async Task UngradedOutcomesEarnCreditsWithoutCreatingAnAverage()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        await store.SaveExamAsync(Exam("Synthetic pass/fail", 3m, ExamOutcome.PassFail), 0);
        await store.SaveExamAsync(Exam("Synthetic recognition", 4m, ExamOutcome.Recognized), 0);
        Assert.Equal(new ExamSummary(7m, 0m, 0m, null), await store.GetExamSummaryAsync());
    }

    /// <summary>Invalid grade, honors, CFU and outcome combinations are rejected before any durable record is created.</summary>
    [Theory]
    [InlineData(ExamOutcome.Passed, 17, false, 6, false)]
    [InlineData(ExamOutcome.Passed, 31, false, 6, false)]
    [InlineData(ExamOutcome.Passed, 29, true, 6, false)]
    [InlineData(ExamOutcome.Passed, 24, false, 0, false)]
    [InlineData(ExamOutcome.Passed, 24, false, -1, false)]
    [InlineData(ExamOutcome.PassFail, 24, false, 6, false)]
    [InlineData(ExamOutcome.Planned, 24, false, 6, false)]
    [InlineData(ExamOutcome.Failed, 24, false, 6, false)]
    [InlineData(ExamOutcome.Recognized, null, false, 6, true)]
    [InlineData(ExamOutcome.Passed, 24, false, 6, true)]
    [InlineData(ExamOutcome.Passed, null, false, 6, false)]
    public async Task InvalidExamInputCannotBecomeAStoredRecord(ExamOutcome outcome, int? grade, bool honors, int credits, bool include)
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        PersonalExamDraft draft = Exam("Synthetic invalid exam", credits, outcome, grade) with { Honors = honors, IncludeRecognizedInAverage = include };
        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.SaveExamAsync(draft, 0));
        Assert.Empty(await store.GetExamsAsync(true));
    }

    /// <summary>Task views filter and order copies without changing persisted state, including latest archived versions.</summary>
    [Fact]
    public async Task TaskFilteringAndOrderingRemainSeparateFromThePersistedModel()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        PersonalTask first = await store.SaveTaskAsync(new(Guid.NewGuid(), "Later", "", TaskPriority.High, new DateOnly(2026, 6, 2), PersonalTaskState.Open), 0);
        PersonalTask second = await store.SaveTaskAsync(new(Guid.NewGuid(), "Sooner", "literal match", TaskPriority.Low, new DateOnly(2026, 6, 1), PersonalTaskState.Open), 0);
        PersonalTask completed = await store.SaveTaskAsync(new(Guid.NewGuid(), "Completed", "", TaskPriority.None, null, PersonalTaskState.Completed), 0);
        IReadOnlyList<PersonalTask> original = await store.GetTasksAsync();
        IReadOnlyList<PersonalTask> byDue = PersonalQueries.Tasks(original, PersonalTaskState.Open);
        Assert.Collection(byDue, task => Assert.Equal(second, task), task => Assert.Equal(first, task));
        Assert.Equal(first, PersonalQueries.Tasks(original, PersonalTaskState.Open, order: PersonalTaskOrder.Priority)[0]);
        Assert.Equal(second, Assert.Single(PersonalQueries.Tasks(original, dueOnOrBefore: new DateOnly(2026, 6, 1), query: "MATCH")));
        PersonalTask trash = await store.SetTaskTrashAsync(first.Id, true, first.Version);
        Assert.Empty(PersonalQueries.Tasks([first, trash]));
        Assert.Equal(completed, Assert.Single(PersonalQueries.Tasks(original, PersonalTaskState.Completed)));
        Assert.Equal(original, original.OrderBy(task => task.Id).ToArray());
        Assert.Equal(1, (await store.GetTaskAsync(second.Id))!.Version);
        PersonalTask lastDated = first with { Id = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"), DueDate = DateOnly.MaxValue };
        PersonalTask undated = completed with { Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), DueDate = null };
        Assert.Collection(PersonalQueries.Tasks([undated, lastDated]), task => Assert.Equal(lastDated, task), task => Assert.Equal(undated, task));
    }

    /// <summary>Text bounds and unknown enum values reject malformed input rather than truncating or coercing it.</summary>
    [Fact]
    public async Task StrictTaskTextAndEnumBoundsDoNotTruncateUserData()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        PersonalTaskDraft valid = new(Guid.NewGuid(), new string('t', 200), new string('n', 10_000), TaskPriority.None, null, PersonalTaskState.Open);
        await store.SaveTaskAsync(valid, 0);
        PersonalTaskDraft[] invalid =
        [
            valid with { Id = Guid.Empty }, valid with { Id = Guid.NewGuid(), Title = new string('t', 201) },
            valid with { Id = Guid.NewGuid(), Notes = new string('n', 10_001) }, valid with { Id = Guid.NewGuid(), Title = "Control\0byte" },
            valid with { Id = Guid.NewGuid(), Title = "Invalid\ud800" }, valid with { Id = Guid.NewGuid(), Priority = (TaskPriority)999 },
            valid with { Id = Guid.NewGuid(), State = (PersonalTaskState)999 },
        ];
        foreach (PersonalTaskDraft draft in invalid)
        { await Assert.ThrowsAnyAsync<ArgumentException>(() => store.SaveTaskAsync(draft, 0)); }
        Assert.Single(await store.GetTasksAsync(true));
    }

    /// <summary>Creates explicit synthetic exam data without templates or institution-specific assumptions.</summary>
    private static PersonalExamDraft Exam(string title, decimal credits, ExamOutcome outcome, int? grade = null) =>
        new(Guid.NewGuid(), title, "", credits, outcome, null, grade, false);
}
