namespace OpenCnc.Core;

/// <summary>Independent manual and machine pauses; manual resume cannot override XOFF.</summary>
public sealed class FlowControl(IMonotonicClock clock)
{
    private readonly object sync = new();
    private TaskCompletionSource signal = NewSignal();
    private bool xoff, manual, initial;
    private double pausedAt, pausedTotal;
    private double machinePauseAt;
    public byte? LastControl { get; private set; }
    public DateTimeOffset? LastControlAt { get; private set; }
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Blocked { get { lock (sync) return xoff || manual || initial; } }
    public TransferState State { get { lock (sync) return initial ? TransferState.WaitingForMachine : xoff ? TransferState.PausedByXoff : manual ? TransferState.ManuallyPaused : TransferState.Sending; } }
    public (TransferState State, bool ManuallyPaused, byte? LastControl, DateTimeOffset? LastControlAt) Snapshot()
    {
        lock (sync) return (State, manual, LastControl, LastControlAt);
    }
    public double ActiveSeconds { get { lock (sync) return clock.Seconds - pausedTotal - (Blocked ? clock.Seconds - pausedAt : 0); } }
    public void Reset(bool waitForXon)
    {
        lock (sync)
        {
            xoff = LastControl == 0x13; manual = false; initial = waitForXon; pausedAt = clock.Seconds; machinePauseAt = clock.Seconds; pausedTotal = 0;
            Pulse();
        }
    }
    public void Observe(byte value)
    {
        if (value is not (0x11 or 0x13)) return;
        lock (sync)
        {
            var wasBlocked = Blocked;
            LastControl = value; LastControlAt = DateTimeOffset.UtcNow;
            if (value == 0x13) { if (!xoff && !initial) machinePauseAt = clock.Seconds; xoff = true; }
            else { xoff = false; initial = false; }
            Change(wasBlocked);
        }
    }
    public void SetManualPause(bool paused)
    {
        lock (sync) { var was = Blocked; manual = paused; Change(was); }
    }
    private void Change(bool was)
    {
        if (!was && Blocked) pausedAt = clock.Seconds;
        if (was && !Blocked) pausedTotal += clock.Seconds - pausedAt;
        Pulse();
    }
    private void Pulse() { var old = signal; signal = NewSignal(); old.TrySetResult(); }
    public async Task WaitReadyAsync(PacingSettings settings, CancellationToken token)
    {
        while (true)
        {
            Task wait;
            lock (sync)
            {
                if (!Blocked) return;
                var limit = initial ? settings.InitialXonTimeoutSeconds : settings.PauseTimeoutSeconds;
                var start = initial || xoff ? machinePauseAt : pausedAt;
                if (clock.Seconds - start >= limit) throw new TimeoutException(initial ? "Timed out waiting for initial XON. Check CNC mode, wiring and forwarding." : "Pause timeout; transfer stopped. Inspect the machine before restarting.");
                wait = signal.Task;
            }
            await Task.WhenAny(wait, clock.DelayUntilAsync(clock.Seconds + 0.025, token)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
        }
    }
    public async Task WaitActiveDeadlineAsync(double deadline, PacingSettings settings, CancellationToken token)
    {
        while (true)
        {
            await WaitReadyAsync(settings, token).ConfigureAwait(false);
            var left = deadline - ActiveSeconds;
            if (left <= 0) return;
            await clock.DelayUntilAsync(clock.Seconds + Math.Max(0.001, Math.Min(left, 0.01)), token).ConfigureAwait(false);
        }
    }
}
