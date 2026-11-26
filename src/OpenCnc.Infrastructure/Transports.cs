using System.IO.Ports;
using System.Net.Sockets;
using OpenCnc.Core;

namespace OpenCnc.Infrastructure;

public sealed class TransportFactory : ITransportFactory
{
    public IDuplexTransport Create(MachineProfile profile) => profile.Connection switch
    {
        ConnectionKind.WaveshareTcp => new TcpTransport(profile),
        ConnectionKind.Serial => new SerialTransport(profile),
        _ => throw new NotSupportedException("FTP uses the file transfer adapter, not the DNC stream.")
    };
}
public sealed class TcpTransport(MachineProfile profile) : IDuplexTransport
{
    private TcpClient? client;
    private NetworkStream? stream;
    public string Description => client?.Client.LocalEndPoint + " → " + profile.Endpoint;
    public async ValueTask OpenAsync(CancellationToken token)
    {
        client = new TcpClient { NoDelay = true, SendBufferSize = 1024, ReceiveBufferSize = 4096 };
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, profile.KeepAliveSeconds);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, profile.KeepAliveIntervalSeconds);
        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        await client.ConnectAsync(profile.Host, profile.Port, token).ConfigureAwait(false);
        stream = client.GetStream();
        if (profile.TcpAccess != TcpAccess.SharedBroker) return;

        // The client sends nothing during the handshake. A profile aimed at a raw serial
        // server cannot accidentally inject protocol negotiation bytes into the CNC.
        var reply = new byte[BrokerProtocol.Ready.Length];
        try { await stream.ReadExactlyAsync(reply, token).ConfigureAwait(false); }
        catch (EndOfStreamException ex) { throw new IOException("The shared broker closed before granting access. Check the configured broker address and port.", ex); }
        catch (OperationCanceledException ex) when (token.IsCancellationRequested)
        {
            // The session translates the connect deadline into a useful operator message.
            throw new OperationCanceledException("Shared broker did not grant access before the connection ended.", ex, token);
        }
        if (reply.AsSpan().SequenceEqual(BrokerProtocol.Busy)) throw new BrokerBusyException();
        if (reply.AsSpan().SequenceEqual(BrokerProtocol.DeviceUnavailable)) throw new IOException("The broker could not connect to this Waveshare. Check converter power, address and network access from the broker host.");
        if (!reply.AsSpan().SequenceEqual(BrokerProtocol.Ready)) throw new IOException("This endpoint did not return a valid shared broker response. Use Direct for a Waveshare data port.");
    }
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token) => stream!.ReadAsync(buffer, token);
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token)
    {
        using var abort = token.Register(Abort);
        await stream!.WriteAsync(bytes, token).ConfigureAwait(false);
    }
    public void Abort() { try { client?.Client?.Close(0); } catch (ObjectDisposedException) { } }
    public ValueTask DisposeAsync() { Abort(); stream?.Dispose(); client?.Dispose(); return ValueTask.CompletedTask; }
    public static async Task<string> TestReachabilityAsync(MachineProfile profile, CancellationToken token)
    {
        await using var transport = new TcpTransport(profile);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(profile.ConnectTimeoutSeconds));
        await transport.OpenAsync(timeout.Token);
        string result = profile.TcpAccess == TcpAccess.SharedBroker ? "Broker granted access and reached the converter" : "TCP handshake succeeded";
        return $"{transport.Description}; {result}. No program bytes were sent. CNC health is unknown.";
    }
}

public sealed class SerialTransport(MachineProfile profile) : IDuplexTransport
{
    private SerialPort? port;
    public string Description => profile.ComPort + " " + profile.Framing;
    public async ValueTask OpenAsync(CancellationToken token)
    {
        var s = profile.Serial;
        port = new SerialPort(profile.ComPort, s.BaudRate, Enum.Parse<Parity>(s.Parity.ToString()), s.DataBits,
            s.StopBits == 1.5 ? StopBits.OnePointFive : s.StopBits == 2 ? StopBits.Two : StopBits.One)
        {
            // Software flow is handled by our always-running reader so it remains visible to the engine.
            Handshake = s.FlowControl == SerialFlow.RtsCts ? Handshake.RequestToSend : Handshake.None,
            DtrEnable = s.DtrEnable,
            ReadTimeout = 250,
            WriteTimeout = profile.Pacing.WriteTimeoutSeconds * 1000,
            ReadBufferSize = 4096,
            WriteBufferSize = 1024
        };
        using var abort = token.Register(Abort);
        await Task.Run(port.Open, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
    }
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
    {
        // Windows SerialStream async reads do not reliably cancel on all USB drivers. Poll bounded synchronous reads off the UI.
        var temporary = new byte[buffer.Length];
        return await Task.Run(() =>
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                try { int n = port!.Read(temporary, 0, temporary.Length); temporary.AsMemory(0, n).CopyTo(buffer); return n; }
                catch (TimeoutException) { }
            }
        }, token).ConfigureAwait(false);
    }
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token)
    {
        using var abort = token.Register(Abort);
        // DSR gating is software-observed and experimental; .NET SerialPort has no DTR/DSR handshake mode.
        while (profile.Serial.FlowControl == SerialFlow.DtrDsr && !port!.DsrHolding) await Task.Delay(10, token).ConfigureAwait(false);
        var data = bytes.ToArray();
        await Task.Run(() => port!.Write(data, 0, data.Length), token).ConfigureAwait(false);
    }
    public void Abort() { try { port?.Close(); } catch (IOException) { } catch (ObjectDisposedException) { } }
    public ValueTask DisposeAsync() { Abort(); port?.Dispose(); return ValueTask.CompletedTask; }
}
