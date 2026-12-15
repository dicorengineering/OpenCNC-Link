using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenCnc.Core;

public enum ConnectionKind { WaveshareTcp, Serial, Ftp, FanucFocas, HeidenhainLsv2, MazakMatrixFolder }
public enum TcpAccess { Direct, SharedBroker }
public enum SerialParity { None, Odd, Even, Mark, Space }
public enum SerialFlow { None, XonXoff, RtsCts, DtrDsr }
public enum LineEnding { Original, Cr, Lf, CrLf }
public enum ConnectionState { Disconnected, Connecting, Connected, Reconnecting, TransferInterrupted, Error }
public enum TransferState { FileQueued, WaitingForMachine, Sending, PausedByXoff, ManuallyPaused, LocalTransmissionComplete, EstimatedSerialDrainComplete, CncConfirmedComplete, Interrupted, Cancelled, Error }

public sealed record SerialSettings
{
    public int BaudRate { get; init; } = 4800;
    public int DataBits { get; init; } = 7;
    public SerialParity Parity { get; init; } = SerialParity.Even;
    public double StopBits { get; init; } = 1;
    public SerialFlow FlowControl { get; init; } = SerialFlow.XonXoff;
    public bool DtrEnable { get; init; } = true;
    public double BitsPerCharacter => 1 + DataBits + (Parity == SerialParity.None ? 0 : 1) + StopBits;
    public double CharactersPerSecond => BaudRate / BitsPerCharacter;
    public void Validate()
    {
        if (BaudRate is < 50 or > 4_000_000 || DataBits is < 5 or > 8 || StopBits is not (1 or 1.5 or 2))
            throw new ArgumentException("Invalid serial framing. Use 5–8 data bits, 1/1.5/2 stop bits, and a positive supported baud rate.");
        if (!Enum.IsDefined(Parity) || !Enum.IsDefined(FlowControl)) throw new ArgumentException("Unknown serial mode.");
    }
}

public sealed record PacingSettings
{
    public int MaxChunkBytes { get; init; } = 8;
    public int MaxBurstBytes { get; init; } = 8;
    public int MaxOutstandingBytes { get; init; } = 16;
    public double RateFraction { get; init; } = 0.8;
    public double CharacterDelayMs { get; init; }
    public double LineDelayMs { get; init; }
    public int InitialDelayMs { get; init; } = 250;
    public bool WaitForInitialXon { get; init; } = true;
    public int InitialXonTimeoutSeconds { get; init; } = 60;
    public int PauseTimeoutSeconds { get; init; } = 300;
    public int WriteTimeoutSeconds { get; init; } = 10;
    public int ReceiveSilenceTimeoutSeconds { get; init; } // 0 disables; silence is valid on raw DNC.
    public int DrainGuardMs { get; init; } = 500;
    public int BurstLimit => Math.Min(MaxChunkBytes, Math.Min(MaxBurstBytes, MaxOutstandingBytes));
    public void Validate()
    {
        if (MaxChunkBytes is < 1 or > 4096 || MaxBurstBytes is < 1 or > 4096 || MaxOutstandingBytes is < 1 or > 65536)
            throw new ArgumentException("Chunk/burst limits must be 1–4096; estimated outstanding allowance 1–65536 bytes.");
        if (!double.IsFinite(RateFraction) || RateFraction is <= 0 or > 1 || !double.IsFinite(CharacterDelayMs) || !double.IsFinite(LineDelayMs) || CharacterDelayMs is < 0 or > 60000 || LineDelayMs is < 0 or > 60000)
            throw new ArgumentException("Rate must be greater than zero and at most 1; delays must be 0–60000 ms.");
        if (InitialDelayMs is < 0 or > 60000 || DrainGuardMs is < 0 or > 60000 || InitialXonTimeoutSeconds is < 1 or > 86400 || PauseTimeoutSeconds is < 1 or > 86400 || WriteTimeoutSeconds is < 1 or > 3600 || ReceiveSilenceTimeoutSeconds is < 0 or > 86400)
            throw new ArgumentException("Invalid timeout setting.");
    }
}

public sealed record ProgramOptions
{
    public LineEnding LineEnding { get; init; }
    public bool AddPercentDelimiters { get; init; }
    public string EncodingName { get; init; } = "us-ascii";
    public string Prefix { get; init; } = "";
    public string Suffix { get; init; } = "";
    public bool TransformEnabled => LineEnding != LineEnding.Original || AddPercentDelimiters || Prefix.Length > 0 || Suffix.Length > 0;
}

public sealed record FtpSettings
{
    public string Username { get; init; } = "";
    public string RemoteDirectory { get; init; } = "/";
    public bool Passive { get; init; } = true;
    public bool ExplicitTls { get; init; }
    public int TimeoutSeconds { get; init; } = 15;
    public int ConnectRetries { get; init; } = 2;
    public string EncodingName { get; init; } = "utf-8";
    public string FilenamePattern { get; init; } = @"^[A-Za-z0-9_.-]+$";
}

public sealed record MachineProfile
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "New machine";
    public string Manufacturer { get; init; } = "Fanuc";
    public string Model { get; init; } = "Unverified control";
    public string Group { get; init; } = "Shop floor";
    public ConnectionKind Connection { get; init; }
    public TcpAccess TcpAccess { get; init; }
    public string DeviceWebHost { get; init; } = "";
    public string Host { get; init; } = "172.16.0.200";
    public int Port { get; init; } = 4196;
    public string ComPort { get; init; } = "COM1";
    public SerialSettings Serial { get; init; } = new();
    public PacingSettings Pacing { get; init; } = new();
    public ProgramOptions Program { get; init; } = new();
    public FtpSettings Ftp { get; init; } = new();
    public bool DncCommissioned { get; init; }
    public bool DncLineStartEnabled { get; init; }
    public string CommissioningNotes { get; init; } = "";
    public string LibraryPath { get; init; } = "";
    public string ProgramExtensions { get; init; } = ".nc,.tap,.txt,.cnc,.eia";
    public int ConnectTimeoutSeconds { get; init; } = 5;
    public int KeepAliveSeconds { get; init; } = 10;
    public int KeepAliveIntervalSeconds { get; init; } = 3;
    public int ReconnectMinMs { get; init; } = 500;
    public int ReconnectMaxMs { get; init; } = 15000;
    public bool AutoReconnect { get; init; } = true;
    public bool ConnectOnStartup { get; init; } = true;
    public string NativeProgramDirectory { get; init; } = @"TNC:\";
    public string DefaultCncFolder { get; init; } = "";
    public string MatrixIoFolder { get; init; } = "";
    public string OwnershipNote { get; init; } = "Local process only; use broker for shared workstation access.";
    public string Endpoint => Connection switch
    {
        ConnectionKind.Serial => ComPort,
        ConnectionKind.MazakMatrixFolder => MatrixIoFolder,
        _ => $"{Host}:{Port}"
    };
    [JsonIgnore] public bool UsesNativeProgramFiles => Connection is ConnectionKind.FanucFocas or ConnectionKind.HeidenhainLsv2;
    [JsonIgnore] public bool UsesProgramDirectory => UsesNativeProgramFiles || Connection == ConnectionKind.MazakMatrixFolder;
    [JsonIgnore] public bool UsesSerialFraming => Connection is ConnectionKind.Serial or ConnectionKind.WaveshareTcp;
    [JsonIgnore] public bool UsesSharedBroker => Connection == ConnectionKind.WaveshareTcp && TcpAccess == TcpAccess.SharedBroker;
    [JsonIgnore] public string ConnectionLabel => Connection switch
    {
        ConnectionKind.Serial => "Physical RS232",
        ConnectionKind.Ftp => Ftp.ExplicitTls ? "Explicit FTPS" : "FTP",
        ConnectionKind.FanucFocas => "FANUC FOCAS2 · program memory",
        ConnectionKind.HeidenhainLsv2 => "HEIDENHAIN LSV2 · program files",
        ConnectionKind.MazakMatrixFolder => "Mazatrol Matrix Nexus · HD I/O folder",
        _ => TcpAccess == TcpAccess.SharedBroker ? "Waveshare TCP · shared broker" : "Waveshare TCP · direct"
    };
    public string Framing => $"{Serial.BaudRate} · {Serial.DataBits}{Serial.Parity.ToString()[0]}{Serial.StopBits}";
    public string[] GetProgramExtensions() => (ProgramExtensions ?? "")
        .Split([',', ';', ' ', '\t'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(extension => extension.StartsWith("*.") ? extension[1..] : extension.StartsWith('.') ? extension : "." + extension)
        .Where(extension => extension.Length > 1 && extension.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '+' or '-'))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public bool AllowsProgramFile(string path) => GetProgramExtensions().Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public void Validate()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || !Enum.IsDefined(Connection)) throw new ArgumentException("Machine ID, name, and connection type are required.");
        if (Connection == ConnectionKind.Serial && !System.Text.RegularExpressions.Regex.IsMatch(ComPort, @"^COM\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) throw new ArgumentException("Use a Windows COM port name, for example COM3.");
        if (Connection == ConnectionKind.MazakMatrixFolder &&
            (string.IsNullOrWhiteSpace(MatrixIoFolder) || !Path.IsPathFullyQualified(MatrixIoFolder.Trim())))
            throw new ArgumentException("Enter the full path to the Mazak HD I/O folder on a drive or network share.");
        if (Connection is not (ConnectionKind.Serial or ConnectionKind.MazakMatrixFolder) && (string.IsNullOrWhiteSpace(Host) || Host.Contains('/') || Host.Contains('@') || Host.Any(char.IsWhiteSpace) || Port is < 1 or > 65535)) throw new ArgumentException("Enter a hostname/IP without a scheme and a port from 1–65535.");
        if (!Enum.IsDefined(TcpAccess)) throw new ArgumentException("Unknown TCP access mode.");
        if (!string.IsNullOrEmpty(DeviceWebHost) && Uri.CheckHostName(DeviceWebHost) == UriHostNameType.Unknown)
            throw new ArgumentException("Enter the Waveshare web hostname or IP without a URL scheme, port or path.");
        if (ConnectTimeoutSeconds is < 1 or > 300 || KeepAliveSeconds is < 1 or > 3600 || KeepAliveIntervalSeconds is < 1 or > 300 || ReconnectMinMs < 100 || ReconnectMaxMs < ReconnectMinMs || ReconnectMaxMs > 300000) throw new ArgumentException("Invalid connection timing.");
        Serial.Validate(); Pacing.Validate();
        if (Connection == ConnectionKind.WaveshareTcp && Serial.FlowControl is SerialFlow.RtsCts or SerialFlow.DtrDsr) throw new ArgumentException("Raw TCP cannot control or observe RS232 handshake pins. Configure and validate device hardware flow control separately.");
        if (Pacing.WaitForInitialXon && Serial.FlowControl != SerialFlow.XonXoff && Connection is ConnectionKind.WaveshareTcp or ConnectionKind.Serial) throw new ArgumentException("Wait-for-XON requires XON/XOFF flow control.");
        if (Ftp.TimeoutSeconds is < 1 or > 300 || Ftp.ConnectRetries is < 0 or > 10) throw new ArgumentException("Invalid FTP timeout/retry setting.");
        _ = new System.Text.RegularExpressions.Regex(Ftp.FilenamePattern, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100));
    }
}

public static class ProfileJson
{
    public static JsonSerializerOptions Options { get; } = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public static string Export(IEnumerable<MachineProfile> profiles) => JsonSerializer.Serialize(profiles, Options);
    public static MachineProfile[] Import(string json)
    {
        var profiles = JsonSerializer.Deserialize<MachineProfile[]>(json, Options) ?? throw new FormatException("No profiles found.");
        if (profiles.Length > 1000 || profiles.Select(p => p.Id).Distinct().Count() != profiles.Length) throw new FormatException("Too many profiles or duplicate IDs.");
        foreach (var p in profiles) p.Validate();
        return profiles;
    }
}
