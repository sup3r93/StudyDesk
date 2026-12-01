using StudyDesk.Desktop.Study;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks the production native reservation without opening a picker, window or Chromium process.</summary>
public sealed class ImageInsertionGateTests
{
    /// <summary>Page navigation stays blocked while evaluation and the following save are independently pending.</summary>
    [Fact]
    public async Task BusyReservationCoversEvaluationAndDurableSave()
    {
        ImageInsertionGate gate = new();
        bool busy = false;
        Guid selected = Guid.NewGuid();
        Guid initial = selected;
        TaskCompletionSource evaluated = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int competingOperations = 0;
        Task insertion = gate.RunAsync(() => !busy, value => busy = value, async () =>
        {
            await evaluated.Task;
            saving.SetResult();
            await saved.Task;
            Assert.Equal(initial, selected);
        });
        Assert.True(gate.IsReserved);
        Assert.True(busy);
        AttemptPageNavigation(Guid.NewGuid());
        await gate.RunAsync(() => !busy, value => busy = value, () => { competingOperations++; return Task.CompletedTask; });
        Assert.Equal(0, competingOperations);
        evaluated.SetResult();
        await saving.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(busy);
        AttemptPageNavigation(Guid.NewGuid());
        Assert.Equal(initial, selected);
        saved.SetResult();
        await insertion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(gate.IsReserved);
        Assert.False(busy);
        Guid next = Guid.NewGuid();
        AttemptPageNavigation(next);
        Assert.Equal(next, selected);

        // Uses the same busy predicate as MainWindow navigation and close handlers; no UI is executed here.
        void AttemptPageNavigation(Guid pageId)
        {
            if (!busy)
            {
                selected = pageId;
            }
        }
    }

    /// <summary>A failed renderer operation cannot leave navigation locked indefinitely.</summary>
    [Fact]
    public async Task FailureReleasesTheNativeBusyState()
    {
        ImageInsertionGate gate = new();
        bool busy = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.RunAsync(() => true, value => busy = value,
            () => throw new InvalidOperationException("Synthetic evaluation failure.")));
        Assert.False(gate.IsReserved);
        Assert.False(busy);
    }

    /// <summary>A disallowed native context never acquires a reservation or opens the operation.</summary>
    [Fact]
    public async Task RejectedContextNeverStartsTheOperation()
    {
        ImageInsertionGate gate = new();
        bool invoked = false;
        await gate.RunAsync(() => false, _ => throw new InvalidOperationException("Busy must not change."), () => { invoked = true; return Task.CompletedTask; });
        Assert.False(invoked);
        Assert.False(gate.IsReserved);
    }
}
