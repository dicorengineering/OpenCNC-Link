using System.Net;
using System.Net.Sockets;
using OpenCnc.Core;

namespace OpenCnc.Broker;
public sealed record BrokerMapping(string Name, string ListenAddress, int ListenPort, string DeviceHost, int DevicePort, bool ManagedAccess = false);

/// <summary>One client connection per configured machine. Disconnect closes both sides; nothing is replayed.</summary>
public sealed class ExclusiveProxy(BrokerMapping mapping) : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Parse(mapping.ListenAddress), mapping.ListenPort);
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim lease = new(1, 1);
    private Task? accept;
    private Task? activeSession;
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public string? Owner { get; private set; }
    public int RejectedClients { get; private set; }
    public event Action<string>? Status;
    public void Start() { listener.Start(); accept = AcceptAsync(); }
    private async Task AcceptAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop.Token);
                if (!lease.Wait(0))
                {
                    RejectedClients++;
                    using (client)
                    {
                        if (mapping.ManagedAccess) await WriteStatusAsync(client, BrokerProtocol.Busy.ToArray());
                        else client.Client.Close(0);
                    }
                    Status?.Invoke($"{mapping.Name}: rejected competing connection");
                    continue;
                }
                activeSession = ForwardAsync(client);
            }
        }
        catch (OperationCanceledException) { }
    }
    private async Task ForwardAsync(TcpClient client)
    {
        using (client)
        using (var device = new TcpClient { NoDelay = true })
        using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
        {
            try
            {
                Owner = client.Client.RemoteEndPoint?.ToString(); Status?.Invoke($"{mapping.Name}: owner {Owner}");
                client.NoDelay = true;
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                device.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                using var connectionTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                connectionTimeout.CancelAfter(TimeSpan.FromSeconds(4));
                try { await device.ConnectAsync(mapping.DeviceHost, mapping.DevicePort, connectionTimeout.Token); }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                {
                    if (mapping.ManagedAccess) await WriteStatusAsync(client, BrokerProtocol.DeviceUnavailable.ToArray());
                    throw;
                }
                if (mapping.ManagedAccess && !await WriteStatusAsync(client, BrokerProtocol.Ready.ToArray())) return;
                using var close = cancel.Token.Register(() => { client.Dispose(); device.Dispose(); });
                var up = client.GetStream().CopyToAsync(device.GetStream(), 64, cancel.Token);
                var down = device.GetStream().CopyToAsync(client.GetStream(), 64, cancel.Token);
                await Task.WhenAny(up, down); cancel.Cancel();
                try { await Task.WhenAll(up, down); } catch (Exception) when (cancel.IsCancellationRequested) { }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { Status?.Invoke($"{mapping.Name}: session closed ({ex.GetType().Name})"); }
            finally
            {
                client.Dispose();
                device.Dispose();
                Owner = null;
                lease.Release();
                Status?.Invoke($"{mapping.Name}: ownership released; no replay");
            }
        }
    }
    private async Task<bool> WriteStatusAsync(TcpClient client, byte[] status)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            await client.GetStream().WriteAsync(status, deadline.Token);
            return true;
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { return false; }
    }
    public async ValueTask DisposeAsync()
    {
        stop.Cancel(); listener.Stop(); if (accept != null) await accept;
        if (activeSession != null) await activeSession;
        stop.Dispose(); lease.Dispose();
    }
}
