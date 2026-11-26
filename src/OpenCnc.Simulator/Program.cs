using OpenCnc.Simulator;

var port = args.Length > 0 ? int.Parse(args[0]) : 4196;
await using var simulator = new CncSimulator(new SimulatorOptions { Port = port });
simulator.Start();
Console.WriteLine($"OpenCNC simulator on 127.0.0.1:{simulator.Port}; 480 bytes/s serial, 240 bytes/s CNC, finite 128-byte queues.");
Console.WriteLine("P = pause execution 5 seconds, D = disconnect clients, Q = quit. Simulation does not validate hardware.");
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
while (!stop.IsCancellationRequested)
{
    if (!Console.IsInputRedirected && Console.KeyAvailable)
    {
        var key = Console.ReadKey(true).Key;
        if (key == ConsoleKey.Q) break;
        if (key == ConsoleKey.D) simulator.DropConnections();
        if (key == ConsoleKey.P) simulator.PauseExecution(TimeSpan.FromSeconds(5));
    }
    try { await Task.Delay(250, stop.Token); } catch (OperationCanceledException) { break; }
}
Console.WriteLine($"TCP {simulator.AcceptedBytes}; physical {simulator.PhysicalBytes}; overflow {simulator.Overflowed}; XOFF {simulator.XoffCount}.");
