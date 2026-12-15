using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

internal sealed record SerialMonitorSnapshot(byte? Signal, DateTimeOffset? Received, long SentBytes, long ReceivedBytes)
{
    public static SerialMonitorSnapshot From(FlowControl flow, long sent, long received)
    {
        var snapshot = flow.Snapshot();
        return new(snapshot.LastControl, snapshot.LastControlAt, sent, received);
    }
}

internal sealed class SerialSampleWindow
{
    private const int ByteLimit = 64;
    private string hex = "", ascii = "";
    private bool gap;
    public LogEntry? Latest { get; private set; }

    public void Clear()
    {
        hex = ascii = "";
        Latest = null;
        gap = false;
    }

    public void Add(LogEntry entry)
    {
        if (entry.Hex.Length == 0)
        {
            gap = true;
            return;
        }
        if (gap) Clear();
        Latest = entry;
        hex += entry.Hex;
        ascii += entry.Ascii;
        if (ascii.Length > ByteLimit)
        {
            hex = hex[^(ByteLimit * 2)..];
            ascii = ascii[^ByteLimit..];
        }
        gap = entry.PayloadLength > entry.Ascii.Length;
    }

    public string Display(string direction)
    {
        if (Latest == null) return $"Waiting for {direction} bytes";
        return $"{Latest.Time} · {ascii.Length} captured bytes{Environment.NewLine}HEX   {LogEntry.FormatHex(hex)}{Environment.NewLine}ASCII {ascii}";
    }
}

public partial class DashboardViewModel
{
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SerialXonObserved), nameof(SerialXoffObserved))]
    private byte? serialSignal;
    [ObservableProperty] private string serialFlowStatus = "No XON/XOFF received";
    [ObservableProperty] private string serialMonitorTotals = "TX 0 B · RX 0 B";
    [ObservableProperty] private bool captureSerialBytes = true;
    [ObservableProperty] private string serialTxSample = "Waiting for TX bytes";
    [ObservableProperty] private string serialRxSample = "Waiting for RX bytes";
    private LogEntry? displayedTx, displayedRx;

    public ICollectionView SerialLogView { get; }
    public bool SerialMonitorVisible => AdvancedMode && SelectedMachine?.Profile.UsesSerialFraming == true;
    public bool SerialXonObserved => SerialSignal == 0x11;
    public bool SerialXoffObserved => SerialSignal == 0x13;

    partial void OnCaptureSerialBytesChanged(bool value) => UpdateSerialCapture();

    private bool ShouldCaptureSerialBytes(MachineItem machine) => MonitorPayload ||
        (CaptureSerialBytes && machine == SelectedMachine && machine.Profile.UsesSerialFraming);

    private void UpdateSerialCapture()
    {
        foreach (var machine in Machines)
        {
            bool capture = ShouldCaptureSerialBytes(machine);
            if (machine.Session != null) machine.Session.MonitorPayload = capture;
            if (machine.Bridge != null) machine.Bridge.MonitorPayload = capture;
        }
    }

    private void QueueCommunicationEvent(MachineItem machine, CommunicationEvent entry)
    {
        pendingEvents.Enqueue((machine, entry));
        while (pendingEvents.Count > 2000) pendingEvents.TryDequeue(out _);
    }

    private void SerialSelectionChanged()
    {
        OnPropertyChanged(nameof(SerialMonitorVisible));
        SerialLogView.Refresh();
        UpdateSerialCapture();
        RefreshSerialMonitor();
    }

    private static void RecordSerialSample(MachineItem machine, LogEntry entry)
    {
        if (entry.Kind == "TX") machine.SerialTx.Add(entry);
        if (entry.Kind == "RX") machine.SerialRx.Add(entry);
    }

    private void RefreshSerialMonitor()
    {
        if (SelectedTab != SerialMonitorTab || SelectedMachine is not { } machine) return;
        if (!ReferenceEquals(displayedTx, machine.SerialTx.Latest))
        {
            displayedTx = machine.SerialTx.Latest;
            SerialTxSample = machine.SerialTx.Display("TX");
        }
        if (!ReferenceEquals(displayedRx, machine.SerialRx.Latest))
        {
            displayedRx = machine.SerialRx.Latest;
            SerialRxSample = machine.SerialRx.Display("RX");
        }
        var bridge = machine.Bridge is { Opened: true } runningBridge ? runningBridge : null;
        var session = machine.Session;
        var flow = (bridge?.Flow ?? session?.Flow)?.Snapshot();
        var last = flow == null ? machine.LastSerialSession : null;
        bool observing = machine.Profile.Serial.FlowControl == SerialFlow.XonXoff;
        bool waiting = bridge != null || session?.IsBusy == true;
        SerialSignal = observing ? flow?.LastControl ?? last?.Signal : null;

        string status = (observing, waiting, flow?.State, SerialSignal) switch
        {
            (false, _, _, _) => "Software flow control is off for this profile",
            (_, true, TransferState.WaitingForMachine, _) => "Waiting for initial XON",
            (_, _, _, 0x13) => "Last received XOFF",
            (_, _, _, 0x11) => "Last received XON",
            _ => "No XON/XOFF received"
        };
        SerialFlowStatus = SerialSignal.HasValue && (flow?.LastControlAt ?? last?.Received) is { } received
            ? $"{status} at {received.ToLocalTime():T}"
            : status;

        long tx = bridge?.BytesToConverter ?? session?.BytesSent ?? last?.SentBytes ?? 0;
        long rx = bridge?.BytesToComPort ?? session?.BytesReceived ?? last?.ReceivedBytes ?? 0;
        SerialMonitorTotals = $"TX {tx:N0} B · RX {rx:N0} B";
    }
}
