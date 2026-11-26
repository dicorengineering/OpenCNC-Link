using System.Collections.Concurrent;

namespace OpenCnc.Core;

public sealed class EndpointLease : IDisposable
{
    private static readonly ConcurrentDictionary<string, EndpointLease> Owners = new(StringComparer.OrdinalIgnoreCase);
    private readonly string key;

    private EndpointLease(string key) => this.key = key;

    public static EndpointLease Acquire(MachineProfile profile)
    {
        string kind = profile.Connection == ConnectionKind.Serial ? "serial" : "tcp";
        var lease = new EndpointLease($"{kind}:{profile.Endpoint}");
        if (!Owners.TryAdd(lease.key, lease))
            throw new InvalidOperationException($"{profile.Endpoint} is already in use in OpenCNC Link. Disconnect it before switching connection modes.");
        return lease;
    }

    public void Dispose() => Owners.TryRemove(new KeyValuePair<string, EndpointLease>(key, this));
}
