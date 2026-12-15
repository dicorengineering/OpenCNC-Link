namespace OpenCnc.Core;

/// <summary>One manually started session between an existing COM port and a TCP machine.</summary>
public sealed class LegacyComBridge(MachineProfile profile, string bridgePort, ITransportFactory factory) : ITransferConnection
{
    private readonly object flowGate = new();
    private readonly IMonotonicClock clock = new MonotonicClock();
    private IDuplexTransport? converter;
    private long sent, received;
    private int started;
    public FlowControl Flow { get; } = new(new MonotonicClock());
    public long BytesToConverter => Interlocked.Read(ref sent);
    public long BytesToComPort => Interlocked.Read(ref received);
    public bool Opened => Volatile.Read(ref started) != 0;
    public bool MonitorPayload { get; set; }
    public event Action<CommunicationEvent>? Event;

    public async Task RunAsync(CancellationToken token)
    {
        if (profile.Connection != ConnectionKind.WaveshareTcp) throw new ArgumentException("Choose a Waveshare TCP profile for the legacy COM bridge.");
        profile.Validate();
        var localProfile = profile with
        {
            Connection = ConnectionKind.Serial,
            ComPort = bridgePort.Trim().ToUpperInvariant(),
            Serial = profile.Serial with { FlowControl = SerialFlow.None },
            Pacing = profile.Pacing with { WaitForInitialXon = false }
        };
        localProfile.Validate();

        using var comLease = EndpointLease.Acquire(localProfile);
        using var converterLease = EndpointLease.Acquire(profile);
        await using var local = factory.Create(localProfile);
        await using var remote = factory.Create(profile);
        converter = remote;
        using (var connect = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            connect.CancelAfter(TimeSpan.FromSeconds(profile.ConnectTimeoutSeconds));
            try
            {
                await local.OpenAsync(connect.Token).ConfigureAwait(false);
                await remote.OpenAsync(connect.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("The COM port or Waveshare connection did not open in time.");
            }
        }

        token.ThrowIfCancellationRequested();
        Flow.Reset(profile.Pacing.WaitForInitialXon);
        Volatile.Write(ref started, 1);
        Event?.Invoke(CommunicationEvent.Create("Connection", $"COM passthrough connected to {profile.Endpoint}.", false));
        using var relay = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var close = relay.Token.Register(() => { remote.Abort(); local.Abort(); });
        var toCom = CopyDownstreamAsync(remote, local, relay.Token);
        var toConverter = CopyUpstreamAsync(local, relay.Token);
        var first = await Task.WhenAny(toCom, toConverter).ConfigureAwait(false);
        try { await first.ConfigureAwait(false); }
        finally
        {
            await relay.CancelAsync().ConfigureAwait(false);
            try { await Task.WhenAll(toCom, toConverter).ConfigureAwait(false); }
            catch { /* The first completed pump supplies the disconnect reason. */ }
        }
    }

    private async Task CopyUpstreamAsync(IDuplexTransport local, CancellationToken token)
    {
        using var source = new TransportSource(local);
        // The same bounded pacing engine as native transfers. There is no file ending or
        // successful program result for a live COM stream, and no transformation is applied.
        await new TransferEngine(clock).SendAsync(source, profile, this, null, token).ConfigureAwait(false);
        throw new IOException("The local COM stream closed.");
    }

    private async Task CopyDownstreamAsync(IDuplexTransport remote, IDuplexTransport local, CancellationToken token)
    {
        var bytes = new byte[64];
        while (true)
        {
            int count = await remote.ReadAsync(bytes, token).ConfigureAwait(false);
            if (count == 0) throw new IOException("The Waveshare connection closed.");
            // Update our send gate before forwarding the controls, then deliver them unchanged
            // so the legacy application can also throttle writes to the virtual driver queue.
            if (profile.Serial.FlowControl == SerialFlow.XonXoff)
                lock (flowGate)
                    foreach (byte value in bytes.AsSpan(0, count)) Flow.Observe(value);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(profile.Pacing.WriteTimeoutSeconds));
            await local.WriteAsync(bytes.AsMemory(0, count), deadline.Token).ConfigureAwait(false);
            Interlocked.Add(ref received, count);
            Event?.Invoke(CommunicationEvent.Create("RX", $"Forwarded to COM: {count} bytes", MonitorPayload, bytes.AsSpan(0, count)));
            if (profile.Serial.FlowControl == SerialFlow.XonXoff)
                for (int index = 0; index < count; index++)
                    if (bytes[index] is 0x11 or 0x13)
                        Event?.Invoke(CommunicationEvent.Create("Flow", bytes[index] == 0x13 ? "XOFF received from CNC" : "XON received from CNC",
                            MonitorPayload, bytes.AsSpan(index, 1)));
        }
    }

    async ValueTask<bool> ITransferConnection.TryWriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token)
    {
        ValueTask write;
        lock (flowGate)
        {
            token.ThrowIfCancellationRequested();
            if (Flow.Blocked) return false;
            write = converter!.WriteAsync(bytes, token);
        }
        await write.ConfigureAwait(false);
        Interlocked.Add(ref sent, bytes.Length);
        Event?.Invoke(CommunicationEvent.Create("TX", $"Forwarded from COM: {bytes.Length} bytes", MonitorPayload, bytes.Span));
        return true;
    }

    private sealed class TransportSource(IDuplexTransport transport) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => transport.ReadAsync(buffer, cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
