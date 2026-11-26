using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using OpenCnc.Core;

namespace OpenCnc.Simulator;

public sealed record SimulatorOptions
{
    public int Port { get; init; }
    public double SerialBytesPerSecond { get; init; } = 480;
    public double ConsumptionBytesPerSecond { get; init; } = 240;
    public int ConverterCapacity { get; init; } = 128;
    public int CncCapacity { get; init; } = 128;
    public int HighWater { get; init; } = 72;
    public int LowWater { get; init; } = 24;
    public int NetworkReadSize { get; init; } = 7;
    public int LatencyMs { get; init; }
    public int DisconnectAfterBytes { get; init; }
    public bool SendInitialXon { get; init; } = true;
    public bool ConverterHonorsXoff { get; init; }
    public bool ExclusiveClient { get; init; } = true;
    public int CaptureLimit { get; init; } = 1_048_576;
}

/// <summary>Loopback-only test device. Separate finite network-to-serial and CNC execution queues.</summary>
public sealed class CncSimulator : IAsyncDisposable
{
    private readonly SimulatorOptions options;
    private readonly TcpListener listener;
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentDictionary<TcpClient, Task> clients = new();
    private readonly List<Task> allTasks = [];
    private readonly object sync = new();
    private readonly List<byte> received = [];
    private Task? accept;
    private long accepted, physical, executed;
    private DateTimeOffset pauseUntil;
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public bool Overflowed { get; private set; }
    public int PeakConverterQueue { get; private set; }
    public int PeakCncQueue { get; private set; }
    public int XoffCount { get; private set; }
    public int XonCount { get; private set; }
    public int ConnectionCount { get; private set; }
    public int RejectedClients { get; private set; }
    public long AcceptedBytes => Interlocked.Read(ref accepted);
    public long PhysicalBytes => Interlocked.Read(ref physical);
    public long ExecutedBytes => Interlocked.Read(ref executed);
    public byte[] Received { get { lock (sync) return received.ToArray(); } }
    public CncSimulator(SimulatorOptions? options = null)
    {
        this.options = options ?? new();
        if (this.options.LowWater < 0 || this.options.HighWater <= this.options.LowWater || this.options.HighWater >= this.options.CncCapacity || this.options.ConverterCapacity < 1 || this.options.SerialBytesPerSecond <= 0 || this.options.ConsumptionBytesPerSecond <= 0 || this.options.NetworkReadSize < 1) throw new ArgumentException("Invalid simulator buffer/rate configuration.");
        listener = new(IPAddress.Loopback, this.options.Port);
    }
    public void Start() { listener.Start(); accept = AcceptAsync(); }
    public void PauseExecution(TimeSpan duration) { lock (sync) pauseUntil = DateTimeOffset.UtcNow + duration; }
    public void HoldExecution() { lock (sync) pauseUntil = DateTimeOffset.MaxValue; }
    public void ResumeExecution() { lock (sync) pauseUntil = DateTimeOffset.MinValue; }
    public void DropConnections() { foreach (var c in clients.Keys) c.Dispose(); }
    private async Task AcceptAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop.Token);
                if (options.ExclusiveClient && !clients.IsEmpty) { RejectedClients++; client.Dispose(); continue; }
                ConnectionCount++; client.NoDelay = true;
                var task = HandleAsync(client); clients[client] = task;
                lock (sync) allTasks.Add(task);
                _ = task.ContinueWith(_ => { clients.TryRemove(client, out var ignored); client.Dispose(); }, TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) when (stop.IsCancellationRequested) { }
    }
    private async Task HandleAsync(TcpClient client)
    {
        using var local = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var network = client.GetStream();
        var converter = new Queue<byte>(); var cnc = new Queue<byte>(); var queueSync = new object();
        var control = Channel.CreateBounded<byte>(32);
        bool xoff = false;
        void Flow(byte b) { if (!control.Writer.TryWrite(b)) throw new IOException("Flow queue overflow"); if (b == 0x13) XoffCount++; else XonCount++; }
        if (options.SendInitialXon) Flow(0x11);
        var read = Task.Run(async () =>
        {
            var bytes = new byte[options.NetworkReadSize];
            while (true)
            {
                var n = await network.ReadAsync(bytes, local.Token);
                if (n == 0) throw new IOException("Client closed.");
                if (options.LatencyMs > 0) await Task.Delay(options.LatencyMs, local.Token);
                lock (queueSync)
                {
                    foreach (byte b in bytes.AsSpan(0, n))
                    {
                        if (converter.Count >= options.ConverterCapacity) { Overflowed = true; throw new IOException("Converter overflow"); }
                        converter.Enqueue(b); Interlocked.Increment(ref accepted);
                    }
                    PeakConverterQueue = Math.Max(PeakConverterQueue, converter.Count);
                    if (options.DisconnectAfterBytes > 0 && AcceptedBytes >= options.DisconnectAfterBytes) throw new IOException("Injected power loss");
                }
            }
        });
        var flowWriter = Task.Run(async () => { await foreach (var b in control.Reader.ReadAllAsync(local.Token)) await network.WriteAsync(new byte[] { b }, local.Token); });
        var serial = Task.Run(async () =>
        {
            var clock = new MonotonicClock(); double last = clock.Seconds, serialCredit = 0, consumeCredit = 0;
            while (true)
            {
                await Task.Delay(2, local.Token);
                double now = clock.Seconds, elapsed = now - last; last = now;
                serialCredit = Math.Min(options.ConverterCapacity, serialCredit + elapsed * options.SerialBytesPerSecond);
                consumeCredit = Math.Min(options.CncCapacity, consumeCredit + elapsed * options.ConsumptionBytesPerSecond);
                lock (queueSync)
                {
                    if (!options.ConverterHonorsXoff || !xoff)
                    {
                        while (serialCredit >= 1 && converter.Count > 0)
                        {
                            if (cnc.Count >= options.CncCapacity) { Overflowed = true; throw new IOException("CNC receive overflow"); }
                            var b = converter.Dequeue(); cnc.Enqueue(b); serialCredit--; Interlocked.Increment(ref physical);
                            lock (sync) if (received.Count < options.CaptureLimit) received.Add(b);
                            PeakCncQueue = Math.Max(PeakCncQueue, cnc.Count);
                            if (!xoff && cnc.Count >= options.HighWater) { xoff = true; Flow(0x13); }
                        }
                    }
                    if (converter.Count == 0) serialCredit = 0;
                    bool paused; lock (sync) paused = DateTimeOffset.UtcNow < pauseUntil;
                    if (!paused) while (consumeCredit >= 1 && cnc.Count > 0) { cnc.Dequeue(); consumeCredit--; Interlocked.Increment(ref executed); }
                    else consumeCredit = 0;
                    if (cnc.Count == 0) consumeCredit = 0;
                    if (xoff && cnc.Count <= options.LowWater) { xoff = false; Flow(0x11); }
                }
            }
        });
        try { await Task.WhenAny(read, serial, flowWriter); }
        finally { local.Cancel(); client.Dispose(); try { await Task.WhenAll(read, serial, flowWriter); } catch (Exception) { /* Expected injected failures; observable counters retain outcome. */ } }
    }
    public async ValueTask DisposeAsync()
    {
        stop.Cancel(); listener.Stop(); DropConnections();
        if (accept != null) await accept;
        Task[] tasks; lock (sync) tasks = allTasks.ToArray();
        await Task.WhenAll(tasks); stop.Dispose();
    }
}
