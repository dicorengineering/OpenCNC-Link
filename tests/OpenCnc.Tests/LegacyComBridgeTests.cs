using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using OpenCnc.Core;
using OpenCnc.Infrastructure;

namespace OpenCnc.Tests;

public class LegacyComBridgeTests
{
    [Fact]
    public async Task LegacyBytesArePacedByCncFlowAndForwardedWithoutTransformation()
    {
        using var converter = new TcpListener(IPAddress.Loopback, 0);
        converter.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var profile = TestProfile(converter) with { Program = new() { AddPercentDelimiters = true, LineEnding = LineEnding.Lf } };
        var factory = new TestFactory();
        var bridge = new LegacyComBridge(profile, "COM90", factory);
        Task running = bridge.RunAsync(timeout.Token);
        using var client = await converter.AcceptTcpClientAsync(timeout.Token);
        using var stream = client.GetStream();
        await factory.Com.Input.Writer.WriteAsync((byte)'A', timeout.Token);
        await stream.WriteAsync(new byte[] { 0x13, (byte)'Z' }, timeout.Token);
        Assert.Equal(0x13, await factory.Com.Output.Reader.ReadAsync(timeout.Token));
        Assert.Equal((byte)'Z', await factory.Com.Output.Reader.ReadAsync(timeout.Token));
        using (var paused = new CancellationTokenSource(TimeSpan.FromMilliseconds(150)))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.ReadAsync(new byte[1], paused.Token).AsTask());

        await stream.WriteAsync(new byte[] { 0x11 }, timeout.Token);
        Assert.Equal(0x11, await factory.Com.Output.Reader.ReadAsync(timeout.Token));
        byte[] payload = "A\r\nB"u8.ToArray();
        for (int i = 1; i < payload.Length; i++) await factory.Com.Input.Writer.WriteAsync(payload[i], timeout.Token);
        var actual = new byte[payload.Length];
        await stream.ReadExactlyAsync(actual, timeout.Token);
        Assert.Equal(payload, actual);
        Assert.Equal(SerialFlow.None, factory.LocalProfile!.Serial.FlowControl);
        await timeout.CancelAsync();
        await Record.ExceptionAsync(() => running);
        Assert.True(factory.Com.Closed);
        Assert.Equal(payload.Length, bridge.BytesToConverter);
        Assert.Equal(3, bridge.BytesToComPort);
    }

    [Fact]
    public async Task BridgeExcludesNativeSessionReleasesEndpointsAndDoesNotReconnect()
    {
        using var converter = new TcpListener(IPAddress.Loopback, 0);
        converter.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var profile = TestProfile(converter);
        var factory = new TestFactory();
        var bridge = new LegacyComBridge(profile, "COM91", factory);
        Task running = bridge.RunAsync(timeout.Token);
        using var first = await converter.AcceptTcpClientAsync(timeout.Token);
        await first.GetStream().WriteAsync(new byte[] { 0x11 }, timeout.Token);
        Assert.Equal(0x11, await factory.Com.Output.Reader.ReadAsync(timeout.Token));
        await using var native = new ConnectionSession(profile, new TransportFactory());
        await Assert.ThrowsAsync<InvalidOperationException>(() => native.ConnectAsync(timeout.Token));

        first.Dispose();
        await Assert.ThrowsAsync<IOException>(() => running.WaitAsync(timeout.Token));
        Assert.True(factory.Com.Closed);
        using (var noReplay = new CancellationTokenSource(TimeSpan.FromMilliseconds(250)))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => converter.AcceptTcpClientAsync(noReplay.Token).AsTask());
        await native.ConnectAsync(timeout.Token);
        using var second = await converter.AcceptTcpClientAsync(timeout.Token);
    }

    private static MachineProfile TestProfile(TcpListener converter) => new()
    {
        Host = IPAddress.Loopback.ToString(),
        Port = ((IPEndPoint)converter.LocalEndpoint).Port,
        Pacing = new() { WaitForInitialXon = true, InitialDelayMs = 0 }
    };

    private sealed class TestFactory : ITransportFactory
    {
        public TestCom Com { get; } = new();
        public MachineProfile? LocalProfile { get; private set; }
        public IDuplexTransport Create(MachineProfile profile)
        {
            if (profile.Connection != ConnectionKind.Serial) return new TcpTransport(profile);
            LocalProfile = profile;
            return Com;
        }
    }

    private sealed class TestCom : IDuplexTransport
    {
        public Channel<byte> Input { get; } = Channel.CreateUnbounded<byte>();
        public Channel<byte> Output { get; } = Channel.CreateUnbounded<byte>();
        public bool Closed { get; private set; }
        public string Description => "Simulated local COM endpoint";
        public ValueTask OpenAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            var value = await Input.Reader.ReadAsync(cancellationToken);
            buffer.Span[0] = value;
            int count = 1;
            while (count < buffer.Length && Input.Reader.TryRead(out value)) buffer.Span[count++] = value;
            return count;
        }
        public ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
        {
            foreach (var value in bytes.Span) Output.Writer.TryWrite(value);
            return ValueTask.CompletedTask;
        }
        public void Abort() => Closed = true;
        public ValueTask DisposeAsync() { Abort(); return ValueTask.CompletedTask; }
    }
}
