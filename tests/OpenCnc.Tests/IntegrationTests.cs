using OpenCnc.Core;
using OpenCnc.Infrastructure;
using OpenCnc.Simulator;

namespace OpenCnc.Tests;
public class IntegrationTests
{
    private static async Task Until(Func<bool> test, int timeoutMs = 8000)
    {
        using var timeout = new CancellationTokenSource(timeoutMs);
        while (!test()) await Task.Delay(10, timeout.Token);
    }
    [Theory] [InlineData(32)] [InlineData(1200)] public async Task RawTcpFiniteBuffersAndFlowPreserveBytes(int size)
    {
        await using var sim = new CncSimulator(); sim.Start();
        if (size > 128) sim.HoldExecution();
        await using var session = new ConnectionSession(EngineTests.Profile(sim.Port), new TransportFactory()) { MonitorPayload = true };
        List<CommunicationEvent> events = []; session.Event += e => { lock (events) events.Add(e); };
        await session.ConnectAsync();
        byte[] data = Enumerable.Range(0, size).Select(i => (byte)(32 + i % 64)).ToArray();
        using var timeout = new CancellationTokenSource(15000);
        var sending = session.SendAsync(new MemoryStream(data), true, timeout.Token);
        if (size > 128)
        {
            await Until(() => session.Flow.LastControl == 0x13);
            sim.ResumeExecution();
        }
        var result = await sending;
        await Until(() => sim.PhysicalBytes == size);
        Assert.Equal(TransferState.EstimatedSerialDrainComplete, result.State); Assert.Equal(data, sim.Received); Assert.False(sim.Overflowed);
        if (size > 128)
        {
            Assert.True(sim.XoffCount > 0);
            Assert.True(sim.XonCount > 0);
            Assert.Contains(events, entry => entry.Kind == "Flow" && entry.Hex == "13");
            Assert.Contains(events, entry => entry.Kind == "Flow" && entry.Hex == "11");
        }
        Assert.Contains(events, e => e.Kind == "TX"); Assert.Contains(events, e => e.Kind == "RX");
    }
    [Fact] public async Task ExtendedCncPauseDoesNotOverflow()
    {
        await using var sim = new CncSimulator(); sim.Start(); sim.HoldExecution();
        await using var session = new ConnectionSession(EngineTests.Profile(sim.Port), new TransportFactory()); await session.ConnectAsync();
        using var timeout = new CancellationTokenSource(15000);
        var data = Enumerable.Repeat((byte)65, 256).ToArray();
        var sending = session.SendAsync(new MemoryStream(data), true, timeout.Token);
        await Until(() => session.Flow.LastControl == 0x13);
        await Task.Delay(1000, timeout.Token);
        Assert.False(sending.IsCompleted);
        Assert.Equal(0, sim.ExecutedBytes);
        Assert.False(sim.Overflowed);
        sim.ResumeExecution();
        var result = await sending;
        await Until(() => sim.PhysicalBytes == data.Length);
        Assert.Equal(TransferState.EstimatedSerialDrainComplete, result.State);
        Assert.Equal(data, sim.Received);
        Assert.False(sim.Overflowed);
    }
    [Fact] public async Task IdlePowerLossReconnectsWithoutProgramBytes()
    {
        await using var sim = new CncSimulator(); sim.Start();
        await using var session = new ConnectionSession(EngineTests.Profile(sim.Port), new TransportFactory()); await session.ConnectAsync();
        await Until(() => sim.ConnectionCount == 1); sim.DropConnections();
        await Until(() => sim.ConnectionCount >= 2 && session.State == ConnectionState.Connected);
        Assert.Equal(0, sim.AcceptedBytes); Assert.True(session.ReconnectAttempts > 0);
    }
    [Fact] public async Task DisconnectDuringSendLatchesInterruptionAndNeverReplays()
    {
        await using var sim = new CncSimulator(new() { DisconnectAfterBytes = 40 }); sim.Start();
        await using var session = new ConnectionSession(EngineTests.Profile(sim.Port), new TransportFactory()); await session.ConnectAsync();
        TransferMetrics? last = null;
        session.Progress += metrics => last = metrics;
        var result = await session.SendAsync(new MemoryStream(Enumerable.Repeat((byte)'\n', 500).ToArray()), true);
        Assert.Equal(TransferState.Interrupted, result.State); Assert.True(session.RequiresAcknowledgment);
        Assert.NotNull(last);
        Assert.Equal(TransferState.Interrupted, last.State);
        Assert.True(last.LinesSent > 0);
        Assert.Equal(result.BytesSent, last.LinesSent);
        Assert.Equal(last.LinesSent, last.LastAcceptedLine);
        await Until(() => sim.ConnectionCount >= 2);
        var bytes = sim.AcceptedBytes; await Task.Delay(150); Assert.Equal(bytes, sim.AcceptedBytes);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendAsync(new MemoryStream(new byte[1]), true));
        session.AcknowledgeInterruption(); Assert.False(session.RequiresAcknowledgment);
    }
    [Fact] public async Task SameEndpointCannotBeOwnedByTwoLocalSessions()
    {
        await using var sim = new CncSimulator(); sim.Start();
        await using var one = new ConnectionSession(EngineTests.Profile(sim.Port), new TransportFactory());
        await using var two = new ConnectionSession(EngineTests.Profile(sim.Port) with { Id = Guid.NewGuid() }, new TransportFactory());
        await one.ConnectAsync(); await Assert.ThrowsAsync<InvalidOperationException>(() => two.ConnectAsync());
    }
    [Fact] public async Task IndependentMachinesCanOperateConcurrently()
    {
        await using var a = new CncSimulator(); await using var b = new CncSimulator(); a.Start(); b.Start();
        await using var x = new ConnectionSession(EngineTests.Profile(a.Port), new TransportFactory()); await using var y = new ConnectionSession(EngineTests.Profile(b.Port), new TransportFactory());
        await Task.WhenAll(x.ConnectAsync(), y.ConnectAsync());
        var result = await Task.WhenAll(x.SendAsync(new MemoryStream(new byte[16]), false), y.SendAsync(new MemoryStream(new byte[32]), false));
        Assert.All(result, r => Assert.Equal(TransferState.EstimatedSerialDrainComplete, r.State));
    }
    [Fact] public async Task UncommissionedDncIsBlocked()
    {
        await using var session = new ConnectionSession(EngineTests.Profile() with { DncCommissioned = false }, new TransportFactory());
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendAsync(new MemoryStream(new byte[1]), true));
    }
    [Fact] public async Task DripFeedFromAPreparedLineSendsOnlyTheSelectedSuffix()
    {
        await using var sim = new CncSimulator(); sim.Start();
        await using var session = new ConnectionSession(EngineTests.Profile(sim.Port) with { DncLineStartEnabled = true }, new TransportFactory());
        await session.ConnectAsync();
        using var snapshot = new MemoryStream("%\r\nO1000\r\nN100 X1\r\nN200 X2\r\nM30\r\n%\r\n"u8.ToArray());
        await ProgramLineStart.FindAsync(snapshot, 4, "us-ascii");
        var expected = "N200 X2\r\nM30\r\n%\r\n"u8.ToArray();
        var result = await session.SendAsync(snapshot, true);
        await Until(() => sim.PhysicalBytes == expected.Length);
        Assert.Equal(TransferState.EstimatedSerialDrainComplete, result.State);
        Assert.Equal(expected.Length, result.BytesSent);
        Assert.Equal(expected, sim.Received);
    }
    [Fact] public async Task SelectedLineRequiresExplicitCommissioning()
    {
        await using var session = new ConnectionSession(EngineTests.Profile(), new TransportFactory());
        using var snapshot = new MemoryStream("one\r\ntwo"u8.ToArray());
        await ProgramLineStart.FindAsync(snapshot, 2, "us-ascii");
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendAsync(snapshot, true));
    }
    [Fact] public async Task DisconnectWhileWaitingForInitialXonInterruptsImmediately()
    {
        await using var sim = new CncSimulator(new() { SendInitialXon = false }); sim.Start();
        var p = EngineTests.Profile(sim.Port) with { Pacing = EngineTests.Profile().Pacing with { WaitForInitialXon = true } };
        await using var session = new ConnectionSession(p, new TransportFactory()); await session.ConnectAsync();
        var send = session.SendAsync(new MemoryStream(new byte[128]), true);
        await Until(() => session.IsBusy); sim.DropConnections();
        var result = await send.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Equal(TransferState.Interrupted, result.State); Assert.Equal(0, sim.AcceptedBytes);
    }
    [Fact] public async Task CancellationWhileWaitingForXonLatchesInterruption()
    {
        await using var sim = new CncSimulator(new() { SendInitialXon = false }); sim.Start();
        var p = EngineTests.Profile(sim.Port) with { Pacing = EngineTests.Profile().Pacing with { WaitForInitialXon = true } };
        await using var session = new ConnectionSession(p, new TransportFactory()); await session.ConnectAsync(); using var cancel = new CancellationTokenSource();
        var send = session.SendAsync(new MemoryStream(new byte[128]), true, cancel.Token); cancel.Cancel();
        var result = await send.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Equal(TransferState.Cancelled, result.State); Assert.True(session.RequiresAcknowledgment); Assert.Equal(0, sim.AcceptedBytes);
    }
    [Fact] public async Task ShutdownCancelsReconnectBackoff()
    {
        var sim = new CncSimulator(); sim.Start(); var session = new ConnectionSession(EngineTests.Profile(sim.Port), new TransportFactory()); await session.ConnectAsync();
        await sim.DisposeAsync(); await Until(() => session.State != ConnectionState.Connected);
        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)); Assert.Equal(ConnectionState.Disconnected, session.State);
    }
    [Fact] public async Task ReceiveCapturePreservesPayloadAndRetainsPartialOnCancel()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); listener.Start();
        try
        {
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            await using var session = new ConnectionSession(EngineTests.Profile(port), new TransportFactory());
            var accepting = listener.AcceptTcpClientAsync(); await session.ConnectAsync(); using var peer = await accepting;
            using var output = new MemoryStream(); using var cancel = new CancellationTokenSource();
            var capture = session.ReceiveAsync(output, TimeSpan.FromSeconds(5), cancel.Token);
            byte[] payload = "%\r\nO1001\r\nM30\r\n%"u8.ToArray();
            await peer.GetStream().WriteAsync(payload); await Until(() => output.Length == payload.Length);
            cancel.Cancel(); await Assert.ThrowsAsync<IOException>(() => capture);
            Assert.Equal(payload, output.ToArray()); Assert.True(session.RequiresAcknowledgment);
        }
        finally { listener.Stop(); }
    }
}
