using StudyDesk.Desktop.Study;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks pending evaluation and native reservation together without opening windows or invoking Chromium.</summary>
public sealed class ImageEvaluationAwaiterTests
{
    /// <summary>A slow response leaves navigation blocked through its eventual true result and the following save.</summary>
    [Fact]
    public async Task ThresholdReportsPendingAndKeepsBusyUntilLateSuccessIsSaved()
    {
        ImageInsertionGate gate = new();
        bool busy = false;
        bool saved = false;
        TaskCompletionSource<bool> evaluation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource threshold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource completeSave = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task insertion = gate.RunAsync(() => !busy, value => busy = value, async () =>
        {
            bool inserted = await ImageEvaluationAwaiter.AwaitAsync(evaluation.Task, threshold.Task, pending.SetResult);
            Assert.True(inserted);
            saving.SetResult();
            await completeSave.Task;
            saved = true;
        });
        threshold.SetResult();
        await pending.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(busy);
        Assert.True(gate.IsReserved);
        Assert.False(insertion.IsCompleted);
        Assert.False(evaluation.Task.IsCompleted);
        Assert.False(saved);
        evaluation.SetResult(true);
        await saving.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(busy);
        Assert.True(gate.IsReserved);
        Assert.False(saved);
        completeSave.SetResult();
        await insertion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(saved);
        Assert.False(busy);
        Assert.False(gate.IsReserved);
    }

    /// <summary>A renderer failure after the slow indication propagates and releases the native reservation.</summary>
    [Fact]
    public async Task LateEvaluationFaultReleasesBusyWithoutAcknowledgingASave()
    {
        ImageInsertionGate gate = new();
        bool busy = false;
        bool saved = false;
        TaskCompletionSource<bool> evaluation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource threshold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task insertion = gate.RunAsync(() => !busy, value => busy = value, async () =>
        {
            await ImageEvaluationAwaiter.AwaitAsync(evaluation.Task, threshold.Task, pending.SetResult);
            saved = true;
        });
        threshold.SetResult();
        await pending.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(busy);
        evaluation.SetException(new InvalidOperationException("Synthetic renderer failure."));
        await Assert.ThrowsAsync<InvalidOperationException>(() => insertion.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(saved);
        Assert.False(busy);
        Assert.False(gate.IsReserved);
    }

    /// <summary>A known quick result does not display a misleading pending indication.</summary>
    [Fact]
    public async Task AlreadyCompletedEvaluationDoesNotReportPending()
    {
        bool pending = false;
        bool inserted = await ImageEvaluationAwaiter.AwaitAsync(Task.FromResult(true), Task.CompletedTask, () => pending = true);
        Assert.True(inserted);
        Assert.False(pending);
    }

    /// <summary>The production delay overload returns a known result without depending on its timer.</summary>
    [Fact]
    public async Task ProductionThresholdDoesNotDelayAnImmediateResult()
    {
        bool pending = false;
        bool inserted = await ImageEvaluationAwaiter.AwaitAsync(Task.FromResult(true), TimeSpan.FromSeconds(5), () => pending = true);
        Assert.True(inserted);
        Assert.False(pending);
    }
}
