using System.Text.Json;
using OpenCnc.Broker;

if (args.Length != 1) { Console.WriteLine("Usage: OpenCnc.Broker.exe broker.json (see examples/broker.json). Restrict device network access to this broker; raw forwarding has no user authentication."); return 1; }
var mappings = JsonSerializer.Deserialize<BrokerMapping[]>(await File.ReadAllTextAsync(args[0]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
if (mappings.Select(m => $"{m.DeviceHost.ToLowerInvariant()}:{m.DevicePort}").Distinct().Count() != mappings.Length) throw new ArgumentException("Each device endpoint may appear only once.");
var proxies = new List<ExclusiveProxy>();
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
try
{
    foreach (var mapping in mappings) { var proxy = new ExclusiveProxy(mapping); proxy.Status += Console.WriteLine; proxy.Start(); proxies.Add(proxy); Console.WriteLine($"{mapping.Name}: listening {mapping.ListenAddress}:{proxy.Port}"); }
    await Task.Delay(Timeout.Infinite, stop.Token);
}
catch (OperationCanceledException) { }
finally { foreach (var proxy in proxies) await proxy.DisposeAsync(); }
return 0;
