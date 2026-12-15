using OpenCnc.Core;

namespace OpenCnc.Desktop;

public partial class DashboardViewModel
{
    private void RefreshDiagnostics()
    {
        if (SelectedTab != DiagnosticsTab) return;
        if (SelectedMachine is not { } machine)
        {
            Diagnostics = "Select a machine to inspect its connection.";
            return;
        }

        var profile = machine.Profile;
        if (profile.UsesSerialFraming)
        {
            Diagnostics = SerialDiagnostics(machine);
            return;
        }

        string connectionDetails = profile.Connection switch
        {
            ConnectionKind.FanucFocas or ConnectionKind.HeidenhainLsv2 =>
                $"Connect timeout: {profile.ConnectTimeoutSeconds}s\nCNC folder: {CncFolder}\n" +
                $"Default destination: {(string.IsNullOrWhiteSpace(profile.DefaultCncFolder) ? "Current browser folder" : profile.DefaultCncFolder)}\n" +
                "The app opens a connection for each file operation.",
            ConnectionKind.Ftp => $"Remote folder: {RemoteDirectory}\nDefault destination: {profile.Ftp.RemoteDirectory}\n" +
                $"FTP mode: {(profile.Ftp.Passive ? "Passive" : "Active")}\nTimeout: {profile.Ftp.TimeoutSeconds}s",
            _ => $"HD I/O folder: {CncFolder}\nDefault destination: " +
                (string.IsNullOrWhiteSpace(profile.DefaultCncFolder) ? "Current browser folder" : profile.DefaultCncFolder)
        };

        Diagnostics = $"""
            Connection: {profile.ConnectionLabel}
            Endpoint: {profile.Endpoint}
            Status: {machine.Status}
            Last connection: {machine.LastConnection}

            {connectionDetails}

            {machine.Detail}
            """;
    }

    private static string SerialDiagnostics(MachineItem machine)
    {
        var profile = machine.Profile;
        var session = machine.Session;
        string network = profile.Connection == ConnectionKind.WaveshareTcp
            ? $"Socket path: {session?.LastConnectionDescription ?? "Not connected"}\nKeepalive: {profile.KeepAliveSeconds}s / {profile.KeepAliveIntervalSeconds}s, 3 probes\n"
            : "";
        return $"""
            Connection: {profile.ConnectionLabel}
            Endpoint: {profile.Endpoint}
            {network}Transport state: {session?.State.ToString() ?? machine.Status}
            Expected serial settings: {profile.Framing} · {profile.Serial.FlowControl}
            Theoretical serial rate: {profile.Serial.CharactersPerSecond:N1} bytes/s
            Paced rate: {profile.Serial.CharactersPerSecond * profile.Pacing.RateFraction:N1} bytes/s
            Chunk / burst / estimated outstanding limit: {profile.Pacing.MaxChunkBytes} / {profile.Pacing.MaxBurstBytes} / {profile.Pacing.MaxOutstandingBytes} B
            Local bytes sent: {session?.BytesSent ?? 0:N0} · received: {session?.BytesReceived ?? 0:N0}
            Last RX: {session?.LastReceived?.ToLocalTime().ToString("G") ?? "None"}
            Last control: {(session?.Flow.LastControl is byte value ? $"0x{value:X2} at {session.Flow.LastControlAt:G}" : "None")}
            Last connection: {machine.LastConnection}
            Last disconnect: {session?.LastDisconnected?.ToLocalTime().ToString("G") ?? "None"}
            Reconnect attempts: {session?.ReconnectAttempts ?? 0}
            Ownership: {machine.Owner}
            {profile.OwnershipNote}

            CNC acknowledgment: unavailable for raw TCP/serial.
            Buffer capacity: unknown until measured. Backlog is an estimate.
            An idle connection cannot always be proven healthy. No heartbeat characters are sent.
            Restart safety following interruption: UNKNOWN — inspect machine and device buffers.
            """;
    }
}
