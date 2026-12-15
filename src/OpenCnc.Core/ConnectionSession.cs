using System.Threading.Channels;

namespace OpenCnc.Core;

/// <summary>Single receive loop, exclusive operation, idle-only reconnect, latched interrupted sessions.</summary>
public sealed class ConnectionSession : ITransferConnection, IAsyncDisposable
{
    private readonly object sync = new();
    private readonly ITransportFactory factory;
    private readonly IMonotonicClock clock;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim startGate = new(1, 1);
    private IDuplexTransport? transport;
    private Task? supervisor;
    private CancellationTokenSource? operation;
    private Channel<byte[]>? receiveQueue;
    private bool active, intervention, disposed;
    private Exception? operationFailure;
    private long tx, rx;
    public MachineProfile Profile { get; }
    public FlowControl Flow { get; }
    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
    public bool IsBusy { get { lock (sync) return active; } }
    public bool RequiresAcknowledgment { get { lock (sync) return intervention; } }
    public long BytesSent => Interlocked.Read(ref tx);
    public long BytesReceived => Interlocked.Read(ref rx);
    public DateTimeOffset? LastConnected { get; private set; }
    public DateTimeOffset? LastDisconnected { get; private set; }
    public DateTimeOffset? LastReceived { get; private set; }
    public int ReconnectAttempts { get; private set; }
    public string LastConnectionDescription { get; private set; } = "No connection established";
    public bool MonitorPayload { get; set; }
    public event Action<ConnectionState>? StateChanged;
    public event Action<CommunicationEvent>? Event;
    public event Action<TransferMetrics>? Progress;
    public ConnectionSession(MachineProfile profile, ITransportFactory factory, IMonotonicClock? clock = null)
    {
        profile.Validate(); Profile = profile; this.factory = factory; this.clock = clock ?? new MonotonicClock(); Flow = new(this.clock);
    }
    private void Emit(string kind, string message, ReadOnlySpan<byte> data = default) =>
        Event?.Invoke(CommunicationEvent.Create(kind, message, MonitorPayload, data));
    private void SetState(ConnectionState state) { State = state; StateChanged?.Invoke(state); }
    public async Task ConnectAsync(CancellationToken token = default)
    {
        await startGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (supervisor is { IsCompleted: false }) return;
            var lease = EndpointLease.Acquire(Profile);
            try
            {
                await OpenAsync(token, false).ConfigureAwait(false);
                supervisor = SuperviseAsync(lease);
            }
            catch { lease.Dispose(); throw; }
        }
        finally { startGate.Release(); }
    }
    private async Task OpenAsync(CancellationToken token, bool retry)
    {
        SetState(retry ? ConnectionState.Reconnecting : ConnectionState.Connecting);
        var fresh = factory.Create(Profile);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(Profile.ConnectTimeoutSeconds));
        try
        {
            await fresh.OpenAsync(timeout.Token).ConfigureAwait(false);
            lock (sync) { transport = fresh; LastConnected = DateTimeOffset.UtcNow; LastConnectionDescription = fresh.Description; }
            SetState(intervention ? ConnectionState.TransferInterrupted : ConnectionState.Connected);
            Emit("Connection", $"Connected to {Profile.Endpoint}. This confirms transport connectivity only.");
        }
        catch (Exception ex)
        {
            await fresh.DisposeAsync().ConfigureAwait(false);
            SetState(ConnectionState.Error);
            if (ex is OperationCanceledException && !token.IsCancellationRequested && !lifetime.IsCancellationRequested)
                throw new TimeoutException(Profile.TcpAccess == TcpAccess.SharedBroker
                    ? "The shared broker did not grant access in time. Check the broker address, machine port and network route."
                    : "Connection timed out. Check the endpoint and network or serial connection.", ex);
            throw;
        }
    }
    private async Task SuperviseAsync(EndpointLease lease)
    {
        int backoff = Profile.ReconnectMinMs;
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                IDuplexTransport? current; lock (sync) current = transport;
                try
                {
                    var bytes = new byte[1024];
                    while (true)
                    {
                        int count = await current!.ReadAsync(bytes, lifetime.Token).ConfigureAwait(false);
                        if (count == 0) throw new IOException("Remote endpoint closed the connection.");
                        Interlocked.Add(ref rx, count); LastReceived = DateTimeOffset.UtcNow;
                        Emit("RX", $"Received {count} bytes", bytes.AsSpan(0, count));
                        var payload = new List<byte>(count);
                        for (int i = 0; i < count; i++)
                        {
                            byte b = bytes[i];
                            if (Profile.Serial.FlowControl == SerialFlow.XonXoff && b is 0x11 or 0x13)
                            {
                                lock (sync) Flow.Observe(b);
                                Emit("Flow", b == 0x13 ? "XOFF — paused by CNC" : "XON — ready from CNC", bytes.AsSpan(i, 1));
                            }
                            else payload.Add(b);
                        }
                        lock (sync)
                            if (receiveQueue != null && payload.Count > 0 && !receiveQueue.Writer.TryWrite(payload.ToArray()))
                                throw new IOException("Receive-to-file queue overflow. The operation stopped; data may be incomplete.");
                    }
                }
                catch (Exception ex) when (!lifetime.IsCancellationRequested)
                {
                    lock (sync)
                    {
                        LastDisconnected = DateTimeOffset.UtcNow;
                        if (active) { intervention = true; operationFailure = ex; operation?.Cancel(); }
                        transport = null;
                        receiveQueue?.Writer.TryComplete(ex);
                    }
                    current?.Abort();
                    if (current != null) await current.DisposeAsync().ConfigureAwait(false);
                    SetState(intervention ? ConnectionState.TransferInterrupted : ConnectionState.Disconnected);
                    Emit("Error", active || intervention ? "Transfer interrupted. Delivery unknown; operator acknowledgment required. No replay." : "Connection lost; waiting to reconnect.");
                }
                if (lifetime.IsCancellationRequested) break;
                // Wait for active operation cleanup; never reconnect a running stream.
                while (IsBusy) await Task.Delay(20, lifetime.Token).ConfigureAwait(false);
                if (!Profile.AutoReconnect) break;
                while (!lifetime.IsCancellationRequested)
                {
                    await Task.Delay(backoff, lifetime.Token).ConfigureAwait(false);
                    ReconnectAttempts++;
                    try { await OpenAsync(lifetime.Token, true).ConfigureAwait(false); backoff = Profile.ReconnectMinMs; break; }
                    catch (BrokerBusyException ex)
                    {
                        Emit("Connection", ex.Message);
                        return;
                    }
                    catch (Exception) when (!lifetime.IsCancellationRequested)
                    {
                        Emit("Reconnect", $"Reconnect attempt {ReconnectAttempts} failed.");
                        backoff = Math.Min(Profile.ReconnectMaxMs, backoff * 2);
                    }
                }
            }
        }
        catch (Exception) when (lifetime.IsCancellationRequested) { }
        finally
        {
            IDuplexTransport? last; lock (sync) { last = transport; transport = null; }
            try { if (last != null) await last.DisposeAsync().ConfigureAwait(false); }
            finally { lease.Dispose(); }
        }
    }
    private CancellationToken BeginOperation(CancellationToken token, bool waitForXon, Channel<byte[]>? capture = null)
    {
        lock (sync)
        {
            if (active) throw new InvalidOperationException("A send or receive is already active for this machine.");
            if (intervention) throw new InvalidOperationException("Acknowledge the interrupted session after inspecting the CNC. Restart safety is unknown.");
            if (transport == null || State != ConnectionState.Connected) throw new IOException("Connect to the machine first.");
            operationFailure = null; operation = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            receiveQueue = capture; active = true; Flow.Reset(waitForXon); return operation.Token;
        }
    }
    private void EndOperation()
    {
        lock (sync) { active = false; receiveQueue = null; operation?.Dispose(); operation = null; }
    }
    private void Interrupt(Exception error)
    {
        lock (sync)
        {
            intervention = true; operationFailure ??= error; transport?.Abort();
            SetState(ConnectionState.TransferInterrupted);
        }
        Emit("Interruption", "Session stopped. Bytes already accepted cannot be recalled. Restart safety unknown; inspect CNC and converter queues.");
    }
    public async Task<TransferResult> SendAsync(Stream stream, bool dripFeed, CancellationToken token = default)
    {
        if (dripFeed && !Profile.DncCommissioned) throw new InvalidOperationException("DNC is disabled until this specific machine/profile has completed controlled hardware commissioning.");
        if (dripFeed && stream.CanSeek && stream.Position != 0 && !Profile.DncLineStartEnabled)
            throw new InvalidOperationException("This profile is not commissioned for selected-line starts.");
        var linked = BeginOperation(token, Profile.Pacing.WaitForInitialXon);
        TransferMetrics? latest = null;
        try
        {
            var engine = new TransferEngine(clock);
            var result = await engine.SendAsync(stream, Profile, this, m => { latest = m; Progress?.Invoke(m); }, linked).ConfigureAwait(false);
            lock (sync) { if (operationFailure != null) throw new IOException("Connection failed before operation cleanup.", operationFailure); }
            return result;
        }
        catch (Exception ex)
        {
            var state = token.IsCancellationRequested ? TransferState.Cancelled : operationFailure != null ? TransferState.Interrupted : TransferState.Error;
            Interrupt(ex);
            var message = operationFailure?.Message ?? ex.Message;
            Progress?.Invoke(latest is { } metrics
                ? metrics with { State = state, ApplicationQueuedBytes = 0, EstimatedBufferedBytes = double.NaN, Message = message }
                : new(state, 0, 0, 0, double.NaN, null, 0, 0, TimeSpan.Zero, TimeSpan.Zero, message));
            return new(state, latest?.BytesHandedToTransport ?? 0, null, message + " Delivery/restart safety unknown. No automatic replay.");
        }
        finally { EndOperation(); }
    }
    public async ValueTask<bool> TryWriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token)
    {
        ValueTask write;
        lock (sync)
        {
            token.ThrowIfCancellationRequested();
            if (!active || transport == null || operationFailure != null) throw new IOException("Connection lost during transfer.");
            if (Flow.Blocked) return false;
            if (Profile.Pacing.ReceiveSilenceTimeoutSeconds > 0 && (DateTimeOffset.UtcNow - (LastReceived ?? LastConnected!.Value)).TotalSeconds > Profile.Pacing.ReceiveSilenceTimeoutSeconds)
                throw new TimeoutException("Configured receive-silence timeout expired; no heartbeat bytes were sent.");
            write = transport.WriteAsync(bytes, token);
        }
        await write.ConfigureAwait(false);
        Interlocked.Add(ref tx, bytes.Length);
        Emit("TX", $"Accepted locally: {bytes.Length} bytes", bytes.Span);
        return true;
    }
    public async Task<long> ReceiveAsync(Stream destination, TimeSpan silenceTimeout, CancellationToken token = default)
    {
        var channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(32) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
        var linked = BeginOperation(token, false, channel);
        long total = 0;
        try
        {
            // No automatic ready characters: operator initiates PUNCH at the CNC.
            while (true)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(linked);
                timeout.CancelAfter(silenceTimeout);
                var chunk = await channel.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
                await destination.WriteAsync(chunk, linked).ConfigureAwait(false); total += chunk.Length;
            }
        }
        catch (Exception ex) { Interrupt(ex); throw new IOException($"Receive stopped after {total} bytes. Partial file retained; verify its ending and contents.", ex); }
        finally { EndOperation(); }
    }
    public void SetManualPause(bool paused) { Flow.SetManualPause(paused); Emit("Flow", paused ? "Operator paused transmission" : "Operator pause released; XOFF remains authoritative"); }
    public void AcknowledgeInterruption()
    {
        lock (sync)
        {
            if (active) throw new InvalidOperationException("Wait for the active operation to stop before acknowledging.");
            intervention = false;
            SetState(transport == null ? ConnectionState.Disconnected : ConnectionState.Connected);
        }
        Emit("Operator", "Interruption acknowledged. No program has been restarted.");
    }
    public async ValueTask DisposeAsync()
    {
        lock (sync) { if (disposed) return; disposed = true; lifetime.Cancel(); operation?.Cancel(); transport?.Abort(); }
        if (supervisor != null) await supervisor.ConfigureAwait(false);
        SetState(ConnectionState.Disconnected);
        lifetime.Dispose();
    }
}
