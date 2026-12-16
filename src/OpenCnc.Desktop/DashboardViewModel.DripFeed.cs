using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenCnc.Core;
using System.Windows;

namespace OpenCnc.Desktop;

internal sealed class DripFeedRun(string program, long? startLine)
{
    public string Program { get; } = program;
    public long? StartLine { get; } = startLine;
    public TransferMetrics? Metrics { get; set; }
    public TransferResult? Result { get; set; }
    public long Length { get; set; }
    public byte? LastControl { get; set; }
    public DateTimeOffset? LastControlAt { get; set; }
}

public partial class DashboardViewModel
{
    [ObservableProperty] private string dripFeedStatus = "Ready to select a machine.";
    [ObservableProperty] private string dripFeedSignal = "No XON/XOFF received";
    [ObservableProperty] private string dripFeedProgram = "No program selected";
    [ObservableProperty] private string dripFeedProgress = "0 bytes accepted locally";
    [ObservableProperty] private string dripFeedLineStatus = "";
    [ObservableProperty] private double dripFeedPercent;
    [ObservableProperty] private string dripFeedHint = "";
    [ObservableProperty] private bool canPauseDripFeed;
    [ObservableProperty] private bool canResumeDripFeed;
    [ObservableProperty] private bool canStopDripFeed;

    public bool DripFeedVisible => SelectedMachine?.Profile.UsesSerialFraming == true;
    public bool TransferActionsVisible => SelectedMachine != null && SelectedTab is ProgramTab or RemoteFilesTab;
    public bool ReceiveVisible => SelectedTab == ProgramTab && SelectedMachine is { Profile.Connection: not ConnectionKind.Ftp };

    [RelayCommand]
    private void OpenDripFeed()
    {
        if (DripFeedVisible) SelectedTab = DripFeedTab;
    }

    partial void OnSelectedTabChanged(int value)
    {
        OnPropertyChanged(nameof(TransferActionsVisible));
        OnPropertyChanged(nameof(ReceiveVisible));
        RefreshSendCommands();
        if (value == DripFeedTab) RefreshDripFeed();
        if (value == SerialMonitorTab) RefreshSerialMonitor();
        if (value == DiagnosticsTab) RefreshDiagnostics();
    }

    private bool CanStartDripFeed() => HasProgramToSend() && SelectedMachine is
        { Profile: { UsesSerialFraming: true, DncCommissioned: true } } machine && machine.Session?.RequiresAcknowledgment != true &&
        (machine.Profile.UsesSharedBroker || machine.Session?.State == ConnectionState.Connected);

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanStartDripFeed))]
    private Task DripFeedAsync() => Guard(() => StartSendAsync(true));

    private bool CanStartDripFeedFromLine() => CanStartDripFeed() && SelectedMachine?.Profile.DncLineStartEnabled == true;

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanStartDripFeedFromLine))]
    private Task StartDripFeedFromLineAsync() => Guard(async () =>
    {
        var machine = RequireMachine();
        var document = machine.Document;
        var profile = machine.Profile;
        string? choice = TextPrompt.Ask("Start drip-feed from line",
            "Enter the line number in the transfer copy. This count includes any prefix or delimiter added by the profile.", "", "Review line…");
        if (choice == null) return;
        if (!long.TryParse(choice, out long line) || line < 2)
            throw new InvalidOperationException("Enter a line number of 2 or higher. Use Start drip-feed for the first line.");
        if (SelectedMachine != machine || machine.Profile != profile || machine.Document != document)
            throw new InvalidOperationException("The machine or program changed. Choose a start line again.");
        await StartSendAsync(true, line);
    });

    private static bool ConfirmLineStart(MachineProfile profile, long line, string preview) => ThemedMessageDialog.Confirm(
        Application.Current.MainWindow, "Confirm selected-line start",
        $"Send from transfer line {line:N0} to {profile.Name}?\n\n{preview}\n\n" +
        "The stream begins with this line and omits the earlier blocks. Set up the control for the approved restart point and verify the tool, offsets, and position before starting.", warning: true);

    private void RefreshDripFeed()
    {
        if (SelectedTab != DripFeedTab || SelectedMachine is not { } machine || !DripFeedVisible) return;
        var run = machine.DripFeed;
        var session = machine.Session;
        var flow = session?.Flow.Snapshot();
        bool active = run is { Result: null };
        bool streaming = active && session is { IsBusy: true, State: ConnectionState.Connected };
        CanPauseDripFeed = streaming && flow?.ManuallyPaused == false;
        CanResumeDripFeed = streaming && flow?.ManuallyPaused == true;
        CanStopDripFeed = active;

        var result = run?.Result;
        var metrics = run?.Metrics;
        DripFeedStatus = (active, streaming, flow?.State, result?.State) switch
        {
            (true, true, TransferState.WaitingForMachine, _) => "Waiting for initial XON",
            (true, true, TransferState.PausedByXoff, _) => "Paused by XOFF",
            (true, true, TransferState.ManuallyPaused, _) => "Paused by operator",
            (true, true, _, _) when metrics?.State == TransferState.LocalTransmissionComplete => "Waiting for estimated serial drain",
            (true, true, _, _) => "Streaming program",
            (true, false, _, _) => "Preparing stream",
            (_, _, _, TransferState.EstimatedSerialDrainComplete) => "Estimated serial drain complete",
            (_, _, _, TransferState.Cancelled) => "Drip-feed stopped",
            (_, _, _, TransferState.Error or TransferState.Interrupted) => "Drip-feed interrupted",
            _ => "Ready to set up drip-feed"
        };

        byte? control = flow?.LastControl ?? (session == null ? run?.LastControl : null);
        var controlTime = flow?.LastControlAt ?? (session == null ? run?.LastControlAt : null);
        DripFeedSignal = machine.Profile.Serial.FlowControl != SerialFlow.XonXoff ? "Software flow control is off for this profile" : control switch
        {
            0x11 => $"Last received XON at {controlTime?.ToLocalTime():T}",
            0x13 => $"Last received XOFF at {controlTime?.ToLocalTime():T}",
            _ => "No XON/XOFF received"
        };

        string runLabel = run?.StartLine is { } startLine ? $"{run.Program} · from line {startLine:N0}" : run?.Program ?? "";
        DripFeedProgram = active && run != null ? runLabel : ProgramFileLabel;
        long bytes = result?.BytesSent ?? metrics?.BytesHandedToTransport ?? 0;
        string previousProgram = !active && run != null ? $"{runLabel} · " : "";
        DripFeedProgress = $"{previousProgram}{bytes:N0} bytes and {metrics?.LinesSent ?? 0:N0} line endings accepted locally";
        long firstLine = run?.StartLine ?? 1;
        DripFeedLineStatus = metrics?.LastAcceptedLine is { } acceptedLine
            ? $"{(active ? "Current transfer line" : "Last sent line")} {firstLine + (acceptedLine - 1):N0}"
            : active ? $"Starting at line {firstLine:N0}" : "";
        DripFeedPercent = run is { Length: > 0 } ? Math.Clamp(bytes * 100d / run.Length, 0, 100) : 0;
        DripFeedHint = active
            ? (CanResumeDripFeed, flow?.State) switch
            {
                (true, TransferState.PausedByXoff) => "Resume stream releases your pause. The control also needs to send XON.",
                (true, _) => "Choose Resume stream to continue from the same point.",
                (_, TransferState.WaitingForMachine) => "Waiting for XON (0x11). Put the CNC in its DNC receive mode now.",
                (_, TransferState.PausedByXoff) => "The control paused the stream. Transmission continues when XON arrives.",
                _ => "Use Pause to hold the live stream and Resume stream to continue."
            }
            : machine.InterventionNeeded || session?.RequiresAcknowledgment == true
                ? "Check the control and acknowledge the stop. Then reconnect and use the approved restart point. The progress count is local transmission."
                : GetProgramTransferIssue(machine) is { } issue ? issue
                : !machine.Profile.DncCommissioned ? "This machine profile needs DNC commissioning before it can stream a program."
                : !machine.Profile.UsesSharedBroker && session?.State != ConnectionState.Connected ? "Connect this machine before starting drip-feed."
                : machine.Document == null ? "Choose a program to begin."
                : result?.Message ?? "Set the control to receive in DNC mode before starting.";
    }
}
