using OpenCnc.Core;

namespace OpenCnc.Tests;
public sealed class VirtualClock : IMonotonicClock
{
    public double Seconds { get; set; }
    public Action? OnDelay { get; set; }
    public Task DelayUntilAsync(double deadline, CancellationToken token) { token.ThrowIfCancellationRequested(); Seconds = Math.Max(Seconds, deadline); OnDelay?.Invoke(); return Task.CompletedTask; }
}
public sealed class MemoryConnection(VirtualClock clock) : ITransferConnection
{
    public FlowControl Flow { get; } = new(clock);
    public List<byte> Bytes { get; } = [];
    public List<(double Time, int Count)> Writes { get; } = [];
    public Action? OnWrite { get; set; }
    public ValueTask<bool> TryWriteAsync(ReadOnlyMemory<byte> data, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); if (Flow.Blocked) return ValueTask.FromResult(false);
        Writes.Add((clock.Seconds, data.Length)); Bytes.AddRange(data.ToArray()); OnWrite?.Invoke(); return ValueTask.FromResult(true);
    }
}
public class EngineTests
{
    internal static MachineProfile Profile(int port = 4196) => new() { Host = "127.0.0.1", Port = port, DncCommissioned = true, Pacing = new() { InitialDelayMs = 0, WaitForInitialXon = false, DrainGuardMs = 0 } };
    [Fact] public void FramingCalculates480CharactersPerSecond() => Assert.Equal(480, new SerialSettings().CharactersPerSecond);
    [Fact] public async Task PacingBoundsBurstsAndNeverClaimsAcknowledgment()
    {
        var clock = new VirtualClock(); var link = new MemoryConnection(clock); List<TransferMetrics> metrics = [];
        byte[] data = Enumerable.Range(0, 2048).Select(i => (byte)(i % 128)).ToArray();
        var p = Profile(); var result = await new TransferEngine(clock).SendAsync(new MemoryStream(data), p, link, metrics.Add, default);
        Assert.Equal(data, link.Bytes); Assert.All(link.Writes, w => Assert.InRange(w.Count, 1, p.Pacing.BurstLimit));
        Assert.True(clock.Seconds >= data.Length / (480 * .8) - 1e-8);
        Assert.All(metrics, m => { Assert.Null(m.CncAcknowledgedBytes); Assert.NotEqual(TransferState.CncConfirmedComplete, m.State); Assert.InRange(m.ApplicationQueuedBytes, 0, 8); Assert.InRange(m.EstimatedBufferedBytes, 0, 16); });
        Assert.Contains(metrics, m => m.State == TransferState.LocalTransmissionComplete);
        Assert.Equal(TransferState.EstimatedSerialDrainComplete, result.State);
    }
    [Fact] public async Task SchedulerDelayCannotAccumulateCatchUpBurst()
    {
        var clock = new VirtualClock(); var link = new MemoryConnection(clock); bool delayed = false;
        clock.OnDelay = () => { if (!delayed) { clock.Seconds += 10; delayed = true; } };
        await new TransferEngine(clock).SendAsync(new MemoryStream(new byte[80]), Profile(), link, null, default);
        for (int i = 1; i < link.Writes.Count; i++) Assert.True(link.Writes[i].Time - link.Writes[i-1].Time >= 8 / (480 * .8) - 1e-6);
    }
    [Fact] public async Task XoffDuringWriteStopsNextWriteAndResumesExactly()
    {
        var clock = new VirtualClock(); var link = new MemoryConnection(clock); double resume = 0;
        link.OnWrite = () => { if (link.Writes.Count == 1) { link.Flow.Observe(0x13); resume = clock.Seconds + 5; } };
        clock.OnDelay = () => { if (clock.Seconds >= resume && link.Flow.Blocked) link.Flow.Observe(0x11); };
        var bytes = Enumerable.Range(32, 64).Select(i => (byte)i).ToArray();
        await new TransferEngine(clock).SendAsync(new MemoryStream(bytes), Profile(), link, null, default);
        Assert.Equal(bytes, link.Bytes); Assert.True(link.Writes[1].Time >= 5);
    }
    [Fact] public void ManualResumeCannotOverrideXoff()
    {
        var flow = new FlowControl(new VirtualClock()); flow.Observe(0x13); flow.SetManualPause(true); flow.SetManualPause(false);
        Assert.True(flow.Blocked); flow.Observe(0x11); Assert.False(flow.Blocked);
    }
    [Fact] public void StartingNewTransferCannotForgetIdleXoff()
    {
        var flow = new FlowControl(new VirtualClock()); flow.Observe(0x13); flow.Reset(false); Assert.True(flow.Blocked);
        flow.Observe(0x11); Assert.False(flow.Blocked);
    }
    [Fact] public async Task InitialXonAndPauseTimeoutsAreExplicit()
    {
        var clock = new VirtualClock(); var flow = new FlowControl(clock); flow.Reset(true);
        await Assert.ThrowsAsync<TimeoutException>(() => flow.WaitReadyAsync(new() { InitialXonTimeoutSeconds = 1 }, default));
        flow.Reset(false); flow.Observe(0x13);
        await Assert.ThrowsAsync<TimeoutException>(() => flow.WaitReadyAsync(new() { PauseTimeoutSeconds = 1 }, default));
    }
    [Theory] [InlineData(true)] [InlineData(false)] public async Task CancellationDuringSendingOrXoff(bool paused)
    {
        var clock = new VirtualClock(); var link = new MemoryConnection(clock); using var cancel = new CancellationTokenSource();
        link.OnWrite = () => { if (paused) link.Flow.Observe(0x13); cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new TransferEngine(clock).SendAsync(new MemoryStream(new byte[512]), Profile(), link, null, cancel.Token));
        Assert.Equal(8, link.Bytes.Count);
    }
    [Fact] public async Task CharacterAndCrLfDelaysAppliedOncePerLine()
    {
        var clock = new VirtualClock(); var link = new MemoryConnection(clock); var p = Profile() with { Pacing = Profile().Pacing with { CharacterDelayMs = 5, LineDelayMs = 100 } };
        await new TransferEngine(clock).SendAsync(new MemoryStream("A\r\nB\r\n"u8.ToArray()), p, link, null, default);
        Assert.True(clock.Seconds >= .23 + 6 / (480 * .8) - 1e-6); Assert.All(link.Writes, w => Assert.Equal(1, w.Count));
    }

    [Theory]
    [InlineData("A\r\nB\r\nC", 1, 1, 1, 2, 2, 2, 3)]
    [InlineData("A\nB\rC\r\n", 1, 1, 2, 2, 3, 3, 3)]
    public async Task ReportsTheLineOfTheLastAcceptedByte(string program, params int[] expectedLines)
    {
        var clock = new VirtualClock();
        var link = new MemoryConnection(clock);
        var profile = Profile() with { Pacing = Profile().Pacing with { CharacterDelayMs = 1 } };
        using var source = new MemoryStream(System.Text.Encoding.ASCII.GetBytes(program));
        var updates = new List<TransferMetrics>();
        await new TransferEngine(clock).SendAsync(source, profile, link, updates.Add, default);

        Assert.Null(updates.First().LastAcceptedLine);
        Assert.Equal(expectedLines.Select(line => (long?)line), updates.Where(update => update.State == TransferState.Sending).Select(update => update.LastAcceptedLine));
        Assert.Equal((long?)expectedLines[^1], updates.Last().LastAcceptedLine);
    }
}
