namespace OpenCnc.Core;

public interface ITransferConnection
{
    FlowControl Flow { get; }
    // Returns false if a pause raced the pacing check. Never retries an attempted transport write.
    ValueTask<bool> TryWriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token);
}

public sealed class TransferEngine(IMonotonicClock? clock = null)
{
    private readonly IMonotonicClock clock = clock ?? new MonotonicClock();
    public async Task<TransferResult> SendAsync(Stream source, MachineProfile profile, ITransferConnection connection,
        Action<TransferMetrics>? progress, CancellationToken token)
    {
        profile.Validate();
        var cfg = profile.Pacing;
        var flow = connection.Flow;
        var started = clock.Seconds;
        long read = 0, sent = 0, lines = 0;
        int queued = 0;
        double outstanding = 0, drainDeadline = flow.ActiveSeconds;
        byte previous = 0;
        var length = source.CanSeek ? source.Length - source.Position : 0;
        void Report(TransferState state, string message) => progress?.Invoke(new(state, read, queued, sent, outstanding, null,
            sent / Math.Max(.001, clock.Seconds - started), lines, TimeSpan.FromSeconds(clock.Seconds - started),
            TimeSpan.FromSeconds(Math.Max(0, length - sent) / (profile.Serial.CharactersPerSecond * cfg.RateFraction)), message,
            // A CR or LF belongs to the line it ends. A split CRLF still counts as one ending.
            sent == 0 ? null : lines + (previous is 13 or 10 ? 0 : 1)));
        Report(TransferState.FileQueued, "Streaming source opened; no CNC acknowledgment protocol is configured.");
        await clock.DelayUntilAsync(clock.Seconds + cfg.InitialDelayMs / 1000d, token).ConfigureAwait(false);
        var buffer = new byte[cfg.CharacterDelayMs > 0 ? 1 : cfg.BurstLimit];
        while (true)
        {
            var count = await source.ReadAsync(buffer, token).ConfigureAwait(false);
            if (count == 0) break;
            read += count; queued = count;
            int offset = 0;
            while (offset < count)
            {
                if (flow.Blocked) Report(flow.State, "Paused; no new program writes are submitted. In-flight device data cannot be recalled.");
                await flow.WaitActiveDeadlineAsync(drainDeadline, cfg, token).ConfigureAwait(false);
                outstanding = 0;
                int take = count - offset;
                if (cfg.LineDelayMs > 0)
                    for (int i = offset; i < count; i++) if (buffer[i] is 10 or 13) { take = i - offset + 1; break; }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(cfg.WriteTimeoutSeconds));
                bool accepted;
                try { accepted = await connection.TryWriteAsync(buffer.AsMemory(offset, take), timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("Transport write timed out. Delivery is indeterminate; no bytes will be replayed."); }
                if (!accepted) continue;
                double delay = 0;
                for (int i = offset; i < offset + take; i++)
                {
                    byte b = buffer[i];
                    if (b == 13 || b == 10 && previous != 13) { lines++; delay += cfg.LineDelayMs / 1000d; }
                    previous = b;
                }
                sent += take; queued -= take; outstanding = take; offset += take;
                // Schedule from NOW after local acceptance: no stored tokens and no catch-up bursts.
                var duration = take / (profile.Serial.CharactersPerSecond * cfg.RateFraction) + take * cfg.CharacterDelayMs / 1000d + delay;
                drainDeadline = flow.ActiveSeconds + duration;
                Report(flow.Blocked ? flow.State : TransferState.Sending, "Bytes accepted locally; physical delivery is unconfirmed.");
            }
        }
        Report(TransferState.LocalTransmissionComplete, "All bytes accepted locally; waiting for estimated serial drain.");
        await flow.WaitActiveDeadlineAsync(drainDeadline + cfg.DrainGuardMs / 1000d, cfg, token).ConfigureAwait(false);
        outstanding = 0;
        Report(TransferState.EstimatedSerialDrainComplete, "Estimated serial drain complete — CNC receipt is NOT confirmed. Verify the program at the control.");
        return new(TransferState.EstimatedSerialDrainComplete, sent, null, "Estimated drain only; no CNC acknowledgment available.");
    }
}
