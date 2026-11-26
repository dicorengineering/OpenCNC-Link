namespace OpenCnc.Core;

/// <summary>The managed broker sends one fixed-length status before forwarding device bytes.</summary>
public static class BrokerProtocol
{
    public static ReadOnlySpan<byte> Ready => "OCNC/1 READY\n"u8;
    public static ReadOnlySpan<byte> Busy => "OCNC/1 BUSY!\n"u8;
    public static ReadOnlySpan<byte> DeviceUnavailable => "OCNC/1 ERROR\n"u8;
}

public sealed class BrokerBusyException() : IOException("This CNC already has a workstation connected through the broker. Ask the operator to disconnect, then connect again.");
