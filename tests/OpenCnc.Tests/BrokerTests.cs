using System.Net.Sockets;
using OpenCnc.Broker;
using OpenCnc.Core;
using OpenCnc.Infrastructure;
using OpenCnc.Simulator;

namespace OpenCnc.Tests;
public class BrokerTests
{
    [Fact]
    public async Task SharedAccessGrantsEachConverterIndependentlyAndReleasesOnDisconnect()
    {
        // The Waveshare accepts competing sockets. The broker must enforce the lease.
        await using var firstDevice = new CncSimulator(new() { ExclusiveClient = false }); firstDevice.Start();
        await using var secondDevice = new CncSimulator(new() { ExclusiveClient = false }); secondDevice.Start();
        await using var first = new ExclusiveProxy(new("First", "127.0.0.1", 0, "127.0.0.1", firstDevice.Port, ManagedAccess: true)); first.Start();
        await using var second = new ExclusiveProxy(new("Second", "127.0.0.1", 0, "127.0.0.1", secondDevice.Port, ManagedAccess: true)); second.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var released = new SemaphoreSlim(0);
        first.Status += message => { if (message.Contains("ownership released")) released.Release(); };

        var firstProfile = SharedProfile(first.Port);
        await using (var workstationA = new TcpTransport(firstProfile))
        {
            await workstationA.OpenAsync(timeout.Token);
            await using var workstationB = new TcpTransport(firstProfile);
            await Assert.ThrowsAsync<BrokerBusyException>(() => workstationB.OpenAsync(timeout.Token).AsTask());
            await using var anotherMachine = new TcpTransport(SharedProfile(second.Port));
            await anotherMachine.OpenAsync(timeout.Token);

            var xon = new byte[1];
            Assert.Equal(1, await workstationA.ReadAsync(xon, timeout.Token));
            Assert.Equal(0x11, xon[0]);
            await workstationA.WriteAsync("ABC"u8.ToArray(), timeout.Token);
            await anotherMachine.WriteAsync("XYZ"u8.ToArray(), timeout.Token);
            while (firstDevice.PhysicalBytes < 3 || secondDevice.PhysicalBytes < 3) await Task.Delay(10, timeout.Token);
            Assert.Equal("ABC"u8.ToArray(), firstDevice.Received);
            Assert.Equal("XYZ"u8.ToArray(), secondDevice.Received);
        }

        await released.WaitAsync(timeout.Token);
        await using (var nextOperator = new TcpTransport(firstProfile))
        {
            await nextOperator.OpenAsync(timeout.Token);
            await nextOperator.WriteAsync("D"u8.ToArray(), timeout.Token);
            while (firstDevice.PhysicalBytes < 4) await Task.Delay(10, timeout.Token);
            Assert.Equal("ABCD"u8.ToArray(), firstDevice.Received);
        }
        await released.WaitAsync(timeout.Token);
    }

    [Fact]
    public async Task BrokerModeSendsNoNegotiationBytesToRawEndpoint()
    {
        await using var raw = new CncSimulator(new()); raw.Start();
        await using var client = new TcpTransport(SharedProfile(raw.Port));
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.OpenAsync(deadline.Token).AsTask());
        Assert.Empty(raw.Received);
    }

    private static MachineProfile SharedProfile(int port) => new() { Host = "127.0.0.1", Port = port, TcpAccess = TcpAccess.SharedBroker };

    [Fact] public async Task IndependentClientsCannotInterleaveThroughBroker()
    {
        await using var device = new CncSimulator(new() { ExclusiveClient = false }); device.Start();
        await using var broker = new ExclusiveProxy(new("Test", "127.0.0.1", 0, "127.0.0.1", device.Port)); broker.Start();
        using var one = new TcpClient(); using var two = new TcpClient(); using var timeout = new CancellationTokenSource(5000);
        await one.ConnectAsync("127.0.0.1", broker.Port, timeout.Token);
        var buffer = new byte[1]; Assert.Equal(1, await one.GetStream().ReadAsync(buffer, timeout.Token)); Assert.Equal(0x11, buffer[0]);
        await two.ConnectAsync("127.0.0.1", broker.Port, timeout.Token);
        try { Assert.Equal(0, await two.GetStream().ReadAsync(buffer, timeout.Token)); } catch (IOException) { }
        Assert.Equal(1, broker.RejectedClients); Assert.NotNull(broker.Owner);
        await one.GetStream().WriteAsync("ABC"u8.ToArray(), timeout.Token);
        while (device.PhysicalBytes < 3) await Task.Delay(10, timeout.Token);
        Assert.Equal("ABC"u8.ToArray(), device.Received);
    }
}
