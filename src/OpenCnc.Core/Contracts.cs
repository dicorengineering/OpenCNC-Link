using System.Diagnostics;

namespace OpenCnc.Core;

/// <summary>A write is local acceptance only. Implementations must honor cancellation or abort the handle.</summary>
public interface IDuplexTransport : IAsyncDisposable
{
    string Description { get; }
    ValueTask OpenAsync(CancellationToken cancellationToken);
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);
    ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken);
    void Abort();
}
public interface ITransportFactory { IDuplexTransport Create(MachineProfile profile); }
public interface IMonotonicClock
{
    double Seconds { get; }
    Task DelayUntilAsync(double deadline, CancellationToken token);
}
public sealed class MonotonicClock : IMonotonicClock
{
    public double Seconds => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
    public async Task DelayUntilAsync(double deadline, CancellationToken token)
    {
        while (Seconds < deadline)
        {
            token.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.001, deadline - Seconds)), token).ConfigureAwait(false);
        }
    }
}
public record CommunicationEvent(DateTimeOffset Time, string Kind, string Message, string? Hex = null, string? Ascii = null, int PayloadLength = 0)
{
    internal static CommunicationEvent Create(string kind, string message, bool samplePayload, ReadOnlySpan<byte> data = default)
    {
        var time = DateTimeOffset.UtcNow;
        if (!samplePayload || data.IsEmpty) return new(time, kind, message);
        var sample = data[..Math.Min(64, data.Length)];
        string ascii = new(sample.ToArray().Select(value => value is >= 32 and < 127 ? (char)value : '.').ToArray());
        return new(time, kind, message, Convert.ToHexString(sample), ascii, data.Length);
    }
}
public record TransferMetrics(TransferState State, long FileBytesRead, int ApplicationQueuedBytes, long BytesHandedToTransport,
    double EstimatedBufferedBytes, long? CncAcknowledgedBytes, double BytesPerSecond, long LinesSent, TimeSpan Elapsed, TimeSpan EstimatedRemaining, string Message,
    long? LastAcceptedLine = null);
public record TransferResult(TransferState State, long BytesSent, long? CncAcknowledgedBytes, string Message);
public record TransferHistory(Guid Id, Guid MachineId, string Machine, string File, DateTimeOffset Started, DateTimeOffset Finished,
    string Mode, string State, long Bytes, string Detail, string Sha256);
public interface IProfileStore
{
    Task<IReadOnlyList<MachineProfile>> LoadAsync();
    Task SaveAsync(MachineProfile profile);
    Task DeleteAsync(Guid id);
    Task RecordAsync(TransferHistory history);
    Task<IReadOnlyList<TransferHistory>> HistoryAsync(Guid? machineId = null);
}
public interface ICredentialStore
{
    void Save(Guid machineId, string password);
    string Load(Guid machineId);
    void Delete(Guid machineId);
}
