using System.IO;
using StudyDesk.Desktop.Synchronization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.PersonalSync;

/// <summary>Exercises the actual pairing reservation and awaited pause sequence without constructing a native window.</summary>
public sealed class ServerPairingEntryPolicyTests
{
    /// <summary>Blocks a second association and owner close before the pause completes, then rejects a newly pending close.</summary>
    [Fact]
    public async Task DelayedPauseKeepsReservationAndRechecksClosingBeforeOpening()
    {
        bool busy = false;
        bool closePending = false;
        int pauses = 0;
        int opened = 0;
        int released = 0;
        TaskCompletionSource<IDisposable> drain = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool TryReserve()
        {
            if (busy || closePending) { return false; }
            busy = true;
            return true;
        }
        Task<IDisposable> Pause() { pauses++; return drain.Task; }
        Task Open() { opened++; return Task.CompletedTask; }
        Task<bool> first = ServerPairingEntryPolicy.RunAsync(TryReserve, Pause, () => !closePending, Open, () => busy = false);
        Assert.True(busy);
        Assert.False(first.IsCompleted);
        Assert.False(await ServerPairingEntryPolicy.RunAsync(TryReserve, Pause, () => !closePending, Open, () => busy = false));
        // WindowClosing's existing busy branch cancels owner close rather than disposing native resources.
        bool ownerCloseAllowed = !busy;
        Assert.False(ownerCloseAllowed);
        Assert.Equal(1, pauses);
        Assert.Equal(0, opened);
        closePending = true;
        drain.SetResult(new CallbackLease(() => released++));
        Assert.False(await first.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        Assert.Equal(0, opened);
        Assert.Equal(1, released);
        Assert.False(busy);
    }

    /// <summary>Retains the reservation throughout the awaited modal and releases it even when that path fails.</summary>
    [Fact]
    public async Task ReservationSpansTheCompleteModalAndIsReleasedOnFailure()
    {
        bool busy = false;
        int released = 0;
        TaskCompletionSource finishModal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool TryReserve()
        {
            if (busy) { return false; }
            busy = true;
            return true;
        }
        Task<IDisposable> Pause() => Task.FromResult<IDisposable>(new CallbackLease(() => released++));
        Task<bool> first = ServerPairingEntryPolicy.RunAsync(TryReserve, Pause, () => true, async () =>
        {
            await finishModal.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            throw new InvalidDataException("Synthetic modal failure.");
        }, () => busy = false);
        Assert.True(busy);
        Assert.False(first.IsCompleted);
        Assert.False(await ServerPairingEntryPolicy.RunAsync(TryReserve, Pause, () => true,
            () => throw new Xunit.Sdk.XunitException("An overlapping pairing must not open."), () => busy = false));
        Assert.Equal(0, released);
        finishModal.SetResult();
        await Assert.ThrowsAsync<InvalidDataException>(() => first);
        Assert.Equal(1, released);
        Assert.False(busy);
    }

    private sealed class CallbackLease(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
