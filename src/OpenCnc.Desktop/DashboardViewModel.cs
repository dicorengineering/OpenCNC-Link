using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using OpenCnc.Core;
using OpenCnc.Infrastructure;
using Serilog;

namespace OpenCnc.Desktop;

public partial class MachineItem(MachineProfile profile) : ObservableObject
{
    internal const string IdleOwner = "Unowned locally";
    private const string IdleDetail = "Connect to begin. Transport connectivity does not confirm CNC readiness.";
    internal const string ConnectedDetail = "Connected. Select a program to transfer.";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CardConnection))] private MachineProfile profile = profile;
    public string CardConnection => Profile.Connection switch
    {
        ConnectionKind.FanucFocas => "FANUC FOCAS2",
        ConnectionKind.HeidenhainLsv2 => "HEIDENHAIN LSV2",
        ConnectionKind.MazakMatrixFolder => "Mazatrol Matrix Nexus",
        _ => Profile.UsesSharedBroker ? "Waveshare TCP · broker" : Profile.ConnectionLabel
    };
    [ObservableProperty] private string status = profile.UsesSharedBroker ? "On-demand connection" : "Disconnected";
    [ObservableProperty] private bool isConnected;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasActiveProgram))] private string? currentProgram;
    [ObservableProperty] private string lastConnection = "Never";
    [ObservableProperty] private double percent;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasActiveProgram), nameof(ShowInterruption))] private bool busy;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowInterruption))] private bool interventionNeeded;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HeaderOwner))] private string owner = IdleOwner;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HeaderDetail))] private string detail = InitialDetail(profile);
    public string HeaderOwner => Owner == IdleOwner ? "" : Owner;
    public string HeaderDetail => Detail is IdleDetail or ConnectedDetail ? "" : Detail;
    internal static string InitialDetail(MachineProfile profile) => profile.UsesSharedBroker
        ? "Send program requests access from the shared broker." : IdleDetail;
    [ObservableProperty] private string? legacyPort;
    [ObservableProperty] private string legacyDetail = "Bridge stopped.";
    public ConnectionSession? Session { get; set; }
    public LegacyComBridge? Bridge { get; set; }
    public CancellationTokenSource? Cancellation { get; set; }
    public Task? RunningOperation { get; set; }
    public long ProgramLength { get; set; }
    public TransferMetrics? LatestMetrics { get; set; }
    public bool StartupHandled { get; set; }
    public ProgramDocument? Document { get; set; }
    internal sealed record PendingEdit(ProgramDocument Source, string Text);
    internal Dictionary<string, PendingEdit> Edits { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? DraftText
    {
        get => Document is { } source && Edits.TryGetValue(source.Path, out var edit) ? edit.Text : Document?.Text;
        set
        {
            if (Document is not { } source) return;
            if (value != null && source.HasEdits(value)) Edits[source.Path] = new(source, value);
            else Edits.Remove(source.Path);
        }
    }
    internal Task? SavingProgram { get; set; }
    public int ProgramLoadVersion { get; set; }
    public bool ProgramLoading { get; set; }
    internal DripFeedRun? DripFeed { get; set; }
    internal IReadOnlyList<LibraryEntry>? RecentPrograms { get; set; }
    internal SerialMonitorSnapshot? LastSerialSession { get; set; }
    internal SerialSampleWindow SerialTx { get; } = new();
    internal SerialSampleWindow SerialRx { get; } = new();
    public bool HasActiveProgram => Busy && CurrentProgram != null;
    public bool ShowInterruption => !Busy && InterventionNeeded;

    partial void OnBusyChanged(bool value)
    {
        if (value) return;
        CurrentProgram = null;
        Percent = 0;
    }
}
public record LibraryEntry(string Name, string FullPath, long Size, DateTime Modified, bool IsRecent = false)
{
    [System.Text.Json.Serialization.JsonIgnore] public bool Edited { get; init; }
    public string Section => Edited ? "Unsaved edits" : IsRecent ? "Recent files" : "Folder files";
    [System.Text.Json.Serialization.JsonIgnore] public string FileDetails => $"{FullPath} · {Size:N0} bytes";
}
public record LogEntry(string Time, string Machine, string Kind, string Message, string Hex, string Ascii, Guid MachineId, int PayloadLength = 0)
{
    public string HexBytes => FormatHex(Hex) + OmittedBytes;
    public string AsciiBytes => Ascii + OmittedBytes;
    private string OmittedBytes => Ascii.Length != 0 && PayloadLength > Ascii.Length ? " …" : "";

    internal static string FormatHex(string hex)
    {
        if (hex.Length == 0) return "";
        var bytes = new System.Text.StringBuilder(hex.Length + hex.Length / 2);
        for (int index = 0; index < hex.Length; index += 2)
        {
            if (index > 0) bytes.Append(' ');
            bytes.Append(hex.AsSpan(index, 2));
        }
        return bytes.ToString();
    }
}

public partial class DashboardViewModel : ObservableObject, IAsyncDisposable
{
    private const string InterruptionRequired = "Check the CNC and converter queues, then acknowledge the interruption on this machine.";
    internal const int ProgramTab = 0;
    private const int RemoteFilesTab = 1;
    private const int DiagnosticsTab = 2;
    private const int HistoryTab = 3;
    private const int ComPassthroughTab = 4;
    private const int DripFeedTab = 5;
    private const int SerialMonitorTab = 6;
    private readonly SqliteStore store = new(Path.Combine(App.DataDirectory, "opencnc.db"));
    private readonly DpapiCredentialStore credentials = new(Path.Combine(App.DataDirectory, "credentials"));
    private readonly ConcurrentQueue<(MachineItem Machine, CommunicationEvent Event)> pendingEvents = new();
    private readonly ConcurrentDictionary<Guid, TransferMetrics> pendingMetrics = new();
    private readonly DispatcherTimer timer;
    private CancellationTokenSource libraryScan = new();
    private readonly CancellationTokenSource startupStop = new();
    private Task? startupConnections;
    private Task? manualConnections;
    private Task? shutdownTask;
    private bool shuttingDown;
    private sealed record ErrorNotice(string Text, MachineItem? Machine, string? Action, Func<bool>? Resolved);
    private ErrorNotice? errorNotice;
    public ObservableCollection<MachineItem> Machines { get; } = [];
    public ObservableCollection<RemoteEntry> RemoteFiles { get; } = [];
    public ObservableCollection<LogEntry> Logs { get; } = [];
    public ObservableCollection<TransferHistory> History { get; } = [];
    [ObservableProperty] private string[] legacyPorts = [];
    public ICollectionView MachineView { get; }
    public ICollectionView ProgramView { get; }
    [ObservableProperty] private MachineItem? selectedMachine;
    [ObservableProperty] private LibraryEntry? selectedProgram;
    [ObservableProperty] private RemoteEntry? selectedRemote;
    [ObservableProperty] private string machineSearch = "";
    [ObservableProperty] private string programSearch = "";
    [ObservableProperty] private string libraryPath = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ProgramFileLabel), nameof(HasSelectedProgram))] private string programPath = "";
    [ObservableProperty] private string programText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEditProgram))] private bool programReadOnly = true;
    [ObservableProperty] private string programEditorStatus = "Select a machine and open a program.";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SaveFileCommand))] private bool programHasEdits;
    [ObservableProperty] private string programSummary = "";
    [ObservableProperty] private string notification = "Experimental release · hardware commissioning required before DNC use.";
    [ObservableProperty] private bool notificationIsError;
    [ObservableProperty] private string remoteDirectory = "/";
    [ObservableProperty] private string diagnostics = "Select a machine to inspect its connection.";
    [ObservableProperty] private string byteSummary = "0 B accepted locally";
    [ObservableProperty] private string rateSummary = "0 B/s";
    [ObservableProperty] private string backlogSummary = "0 B estimated";
    [ObservableProperty] private bool monitorPayload;
    [ObservableProperty] private bool groupMachines = true;
    [ObservableProperty] private int selectedTab;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BasicMode), nameof(ComPassthroughVisible), nameof(SerialMonitorVisible), nameof(ModeSwitchLabel))] private bool advancedMode;
    [ObservableProperty] private bool hasTransferMetrics;
    [ObservableProperty] private bool connectAtLaunch = true;
    public bool BasicMode => !AdvancedMode;
    public bool CanEditProgram => !ProgramReadOnly;
    public bool HasSelectedProgram => ProgramPath.Length != 0;
    public string ProgramFileLabel => HasSelectedProgram ? Path.GetFileName(ProgramPath) : "No program selected";
    public event EventHandler? ProgramOpened;
    partial void OnNotificationChanged(string value)
    {
        errorNotice = null;
        NotificationIsError = false;
    }

    internal event EventHandler? ErrorRepeated;

    internal void ShowError(string message) => ReportError(message, null, null, null);

    private void ReportError(string message, MachineItem? machine, string? action, Func<bool>? resolved)
    {
        bool repeated = errorNotice is { } previous && previous.Text == message && previous.Machine == machine && previous.Action == action;
        Notification = message;
        NotificationIsError = true;
        errorNotice = new(message, machine, action, resolved);
        if (repeated) ErrorRepeated?.Invoke(this, EventArgs.Empty);
    }

    private sealed class ConnectionAttemptException(MachineItem machine, Exception cause) :
        IOException($"{machine.Profile.Name} · {machine.Profile.Endpoint}\n{cause.Message}", cause)
    {
        internal MachineItem Machine { get; } = machine;
    }

    private void ReportConnectionError(MachineItem machine, string message) =>
        ReportError(message, machine, null, () => machine.IsConnected || !Machines.Contains(machine));

    private void ClearResolvedError()
    {
        if (errorNotice?.Resolved?.Invoke() == true) Notification = "";
    }
    public string ModeSwitchLabel => AdvancedMode ? "Switch to Basic" : "Switch to Advanced";
    public bool RemoteFilesVisible => SelectedMachine?.Profile.Connection == ConnectionKind.Ftp;
    public bool ComPassthroughVisible => AdvancedMode && SelectedMachine?.Profile.Connection == ConnectionKind.WaveshareTcp;
    public string MachineCount => $"{Machines.Count} machines configured";
    private static string AppVersion => typeof(DashboardViewModel).Assembly.GetName().Version!.ToString(3);
    public DashboardViewModel()
    {
        MachineView = CollectionViewSource.GetDefaultView(Machines);
        MachineView.Filter = item => item is MachineItem m && $"{m.Profile.Name} {m.Profile.Manufacturer} {m.Profile.Model} {m.Profile.Group}".Contains(MachineSearch, StringComparison.OrdinalIgnoreCase);
        ProgramView = CollectionViewSource.GetDefaultView(Programs);
        ProgramView.Filter = item => item is LibraryEntry p && p.Name.Contains(ProgramSearch, StringComparison.OrdinalIgnoreCase);
        ProgramView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LibraryEntry.Section)));
        SerialLogView = new ListCollectionView(Logs) { Filter = item => item is LogEntry entry && entry.MachineId == SelectedMachine?.Profile.Id };
        GroupMachines = store.GetSetting("group", "true") == "true"; ApplyGrouping();
        Theme.Apply(store.GetSetting("theme", "dark"));
        AdvancedMode = store.GetSetting("view-mode", "basic") == "advanced";
        ConnectAtLaunch = store.GetSetting("connect-at-launch", "true") == "true";
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }; timer.Tick += (_, _) => Tick(); timer.Start();
    }
    public async Task InitializeAsync() => await Guard(async () =>
    {
        var profiles = await store.LoadAsync();
        foreach (var p in profiles) Machines.Add(new(p)
        {
            InterventionNeeded = store.GetSetting("interrupted:" + p.Id) == "true",
            LegacyPort = store.GetSetting("legacy-com:" + p.Id)
        });
        SelectedMachine = Machines.FirstOrDefault(); OnPropertyChanged(nameof(MachineCount));
        if (!shuttingDown && ConnectAtLaunch)
        {
            startupConnections = ConnectSavedMachinesAsync(startupStop.Token);
        }
        await RefreshHistoryAsync();
        await RefreshLegacyPortsAsync();
    });
    partial void OnMachineSearchChanged(string value) => MachineView.Refresh();
    partial void OnProgramSearchChanged(string value) => ProgramView.Refresh();
    partial void OnGroupMachinesChanged(bool value) { if (MachineView != null) ApplyGrouping(); store.SetSetting("group", value ? "true" : "false"); }
    private void ApplyGrouping() { MachineView.GroupDescriptions.Clear(); if (GroupMachines) MachineView.GroupDescriptions.Add(new PropertyGroupDescription("Profile.Group")); }
    partial void OnSelectedMachineChanged(MachineItem? oldValue, MachineItem? newValue)
    {
        OnPropertyChanged(nameof(TransferActionsVisible));
        if (oldValue != null) oldValue.PropertyChanged -= OnSelectedMachinePropertyChanged;
        if (newValue != null) newValue.PropertyChanged += OnSelectedMachinePropertyChanged;
        ResetCncBrowser();
        RefreshProgramEditor();
        OnPropertyChanged(nameof(RemoteFilesVisible));
        OnPropertyChanged(nameof(ReceiveVisible));
        OnPropertyChanged(nameof(ComPassthroughVisible));
        OnPropertyChanged(nameof(DripFeedVisible));
        SerialSelectionChanged();
        KeepSelectedTabVisible();
        RefreshDiagnostics();
        RefreshDripFeed();
        ShowMetrics(newValue?.LatestMetrics);
        if (newValue == null)
        {
            LibraryPath = "";
            _ = Guard(ScanLibraryAsync);
            return;
        }
        if (newValue.Profile.UsesProgramDirectory)
        {
            SelectedTab = ProgramTab;
            if (!newValue.Busy && newValue.Status is "CNC file service available" or "HD I/O folder available")
                _ = Guard(() => BrowseCncAsync(newValue, CncFolder));
        }
        LibraryPath = newValue.Profile.LibraryPath; RemoteDirectory = newValue.Profile.Ftp.RemoteDirectory; RemoteFiles.Clear(); SelectedRemote = null;
        _ = Guard(ScanLibraryAsync);
    }
    private void OnSelectedMachinePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MachineItem.Busy) or nameof(MachineItem.InterventionNeeded) or nameof(MachineItem.Status)) RefreshSendCommands();
        if (e.PropertyName is nameof(MachineItem.IsConnected) or nameof(MachineItem.InterventionNeeded) or nameof(MachineItem.Busy))
            ClearResolvedError();
    }

    private void RefreshSendCommands()
    {
        SaveFileCommand.NotifyCanExecuteChanged();
        ChooseProgramCommand.NotifyCanExecuteChanged();
        SendCommand.NotifyCanExecuteChanged();
        DripFeedCommand.NotifyCanExecuteChanged();
        StartDripFeedFromLineCommand.NotifyCanExecuteChanged();
        RefreshCncCommands();
    }

    private void RefreshProgramEditor()
    {
        var machine = SelectedMachine;
        var document = machine?.Document;
        ProgramPath = document?.Path ?? "";
        ProgramReadOnly = document == null || document.ReadOnlyReason != null;
        ProgramText = machine?.DraftText ?? document?.Text ?? "";
        if (document == null) ProgramSummary = "";
        else
        {
            var inspection = document.Inspection;
            string identity = document.IsGZeroLatheSource ? "G-ZERO Lathe source"
                : inspection.ProgramName is { } name ? $"<{name}>"
                : inspection.ProgramNumber ?? (document.IsBinary ? "Binary program" : "Program");
            ProgramSummary = $"Source · {identity} · {inspection.Length:N0} bytes · SHA-256 {inspection.Sha256[..12]}…";
            if (!document.IsBinary) ProgramSummary += "\n" + string.Join(" ", inspection.Warnings);
        }
        UpdateProgramEditorStatus();
        RefreshSendCommands();
    }

    partial void OnProgramTextChanged(string value)
    {
        if (SelectedMachine is { Document: { ReadOnlyReason: null } } machine) machine.DraftText = value;
        UpdateProgramEditorStatus();
    }

    private void UpdateProgramEditorStatus()
    {
        ProgramHasEdits = SelectedMachine is { Document: { } open } current && current.Edits.ContainsKey(open.Path);
        ProgramEditorStatus = SelectedMachine switch
        {
            { } machine when GetProgramTransferIssue(machine) is { } issue => issue,
            { Document: { HasGZeroSetupReport: true, ReadOnlyReason: null } } =>
                ProgramHasEdits ? "The edited G-code will be sent. The G-ZERO setup report stays in the source file."
                : "Posted G-code. The transfer starts after the G-ZERO setup report.",
            { Document: { } document } => document.ReadOnlyReason ?? (ProgramHasEdits ? "Unsaved edits will be used for transfer." : "Edit here to change the transfer copy."),
            { } machine when machine.Profile.GetProgramExtensions().Length > 0 => "Allowed file types: " + string.Join(", ", machine.Profile.GetProgramExtensions()),
            { } => "Set the allowed program extensions in this machine's setup.",
            _ => "Select a machine and open a program."
        };
    }
    partial void OnAdvancedModeChanged(bool value)
    {
        store.SetSetting("view-mode", value ? "advanced" : "basic");
        KeepSelectedTabVisible();
    }
    private void KeepSelectedTabVisible()
    {
        bool visible = SelectedTab switch
        {
            RemoteFilesTab => RemoteFilesVisible,
            DiagnosticsTab or HistoryTab => AdvancedMode,
            ComPassthroughTab => ComPassthroughVisible,
            DripFeedTab => DripFeedVisible,
            SerialMonitorTab => SerialMonitorVisible,
            _ => true
        };
        if (!visible) SelectedTab = ProgramTab;
    }
    partial void OnSelectedProgramChanged(LibraryEntry? value) { if (value != null) _ = Guard(() => LoadProgramAsync(value.FullPath)); }
    partial void OnMonitorPayloadChanged(bool value) => UpdateSerialCapture();
    private async Task Guard(Func<Task> action, [CallerMemberName] string caller = "")
    {
        var previous = errorNotice;
        var machine = SelectedMachine;
        try
        {
            await action();
            ClearResolvedError();
            if (previous != null && ReferenceEquals(previous, errorNotice) && previous.Action == caller && previous.Machine == machine
                && previous.Resolved == null) Notification = "";
        }
        catch (ConnectionAttemptException ex) { ReportConnectionError(ex.Machine, ex.Message); Log.Warning("Connection failed: {Type}", ex.InnerException?.GetType().Name); }
        catch (OperationCanceledException) { Notification = "Operation cancelled. Inspect any partial transfer before retrying."; }
        catch (Exception ex)
        {
            Func<bool>? resolved = (machine, ex.Message) switch
            {
                ({ } m, InterruptionRequired) => () => !m.InterventionNeeded && m.Session?.RequiresAcknowledgment != true,
                ({ } m, "This machine already has an active operation.") => () => !m.Busy && m.Session?.IsBusy != true,
                _ => null
            };
            ReportError(ex.Message, machine, caller, resolved);
            Log.Warning("Operator action failed: {Type}", ex.GetType().Name);
        }
    }
    private MachineItem RequireMachine() => SelectedMachine ?? throw new InvalidOperationException("Select or add a machine first.");
    private static void RequireIdle(MachineItem m) { if (m.Busy || m.Session?.IsBusy == true || m.SavingProgram != null) throw new InvalidOperationException("This machine already has an active operation."); }
    private static void RequireAcknowledged(MachineItem m) { if (m.InterventionNeeded || m.Session?.RequiresAcknowledgment == true) throw new InvalidOperationException(InterruptionRequired); }
    [RelayCommand] private void AddMachine()
    {
        var editor = new ProfileEditor(new MachineProfile()) { Owner = Application.Current.MainWindow };
        if (editor.ShowDialog() == true) _ = Guard(async () => { await store.SaveAsync(editor.Profile); credentials.Save(editor.Profile.Id, editor.Password); var row = new MachineItem(editor.Profile); Machines.Add(row); SelectedMachine = row; OnPropertyChanged(nameof(MachineCount)); });
    }
    [RelayCommand] private async Task AddSimulatorAsync() => await Guard(async () =>
    {
        var profile = new MachineProfile { Name = "Loopback simulator", Manufacturer = "OpenCNC", Model = "Finite-buffer test receiver", Group = "Simulation", Host = "127.0.0.1", DncCommissioned = true, DncLineStartEnabled = true, CommissioningNotes = "Simulator only; not a hardware validation.", Pacing = new() { WaitForInitialXon = false }, OwnershipNote = "Local simulator, no physical CNC attached." };
        await store.SaveAsync(profile); var row = new MachineItem(profile); Machines.Add(row); SelectedMachine = row; OnPropertyChanged(nameof(MachineCount));
        Notification = "Simulator profile added. Start OpenCnc.Simulator.exe, then Connect. No server was started automatically.";
    });
    [RelayCommand] private async Task EditMachineAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); RequireAcknowledged(m);
        m.StartupHandled = true;
        if (m.Session != null) { await m.Session.DisposeAsync(); m.Session = null; }
        m.IsConnected = false;
        m.Status = m.Profile.UsesSharedBroker ? "On-demand connection" : "Disconnected"; m.Owner = MachineItem.IdleOwner;
        var editor = new ProfileEditor(m.Profile, credentials.Load(m.Profile.Id)) { Owner = Application.Current.MainWindow };
        if (editor.ShowDialog() != true) return;
        var edited = editor.Profile;
        if (m.Edits.Count != 0 && (edited.Program.EncodingName != m.Profile.Program.EncodingName ||
            edited.Connection != m.Profile.Connection || m.Edits.Keys.Any(path => !edited.AllowsProgramFile(path))))
            throw new InvalidOperationException("Save or revert the edited programs before changing their connection, encoding or allowed file types.");
        if (edited.Connection != m.Profile.Connection || edited.Host != m.Profile.Host || edited.Port != m.Profile.Port
            || edited.MatrixIoFolder != m.Profile.MatrixIoFolder || edited.NativeProgramDirectory != m.Profile.NativeProgramDirectory)
            edited = edited with { DefaultCncFolder = "" };
        await store.SaveAsync(edited); credentials.Save(edited.Id, editor.Password); m.Profile = edited;
        m.DripFeed = null;
        m.LastSerialSession = null;
        m.SerialTx.Clear();
        m.SerialRx.Clear();
        m.Status = m.Profile.UsesSharedBroker ? "On-demand connection" : "Disconnected"; MachineView.Refresh();
        if (m.Document is { } document && !m.Profile.AllowsProgramFile(document.Path))
        {
            m.Document = null;
            m.DraftText = null;
        }
        if (m == SelectedMachine)
        {
            ResetCncBrowser();
            RemoteDirectory = m.Profile.Ftp.RemoteDirectory;
            RemoteFiles.Clear();
            SelectedRemote = null;
            RefreshProgramEditor();
            LibraryPath = m.Profile.LibraryPath;
            await ScanLibraryAsync();
        }
        OnPropertyChanged(nameof(RemoteFilesVisible));
        OnPropertyChanged(nameof(ReceiveVisible));
        OnPropertyChanged(nameof(ComPassthroughVisible));
        OnPropertyChanged(nameof(DripFeedVisible));
        SerialSelectionChanged();
        KeepSelectedTabVisible();
        RefreshDiagnostics();
    });
    [RelayCommand] private async Task DuplicateMachineAsync() => await Guard(async () =>
    {
        var p = RequireMachine().Profile with { Id = Guid.NewGuid(), Name = RequireMachine().Profile.Name + " copy", DncCommissioned = false, DncLineStartEnabled = false };
        await store.SaveAsync(p); var row = new MachineItem(p); Machines.Add(row); SelectedMachine = row; OnPropertyChanged(nameof(MachineCount));
    });
    [RelayCommand] private async Task RemoveMachineAsync() => await Guard(async () =>
    {
        var machine = RequireMachine();
        RequireIdle(machine);
        machine.StartupHandled = true;
        bool interrupted = machine.InterventionNeeded || machine.Session?.RequiresAcknowledgment == true;
        string confirmation = $"Remove profile {machine.Profile.Name}? Transfer history will remain.";
        if (machine.Edits.Count > 0) confirmation += $"\n\nThis will discard unsaved edits to {machine.Edits.Count} PC program(s).";
        if (interrupted) confirmation += "\n\nAn earlier operation was interrupted. Inspect any attached CNC and converter queues before confirming removal.";
        if (!ThemedMessageDialog.Confirm(Application.Current.MainWindow, "Remove machine", confirmation, warning: interrupted)) return;
        await RunOperationAsync(machine, async _ =>
        {
            await CloseNativeSessionAsync(machine);
            await store.DeleteAsync(machine.Profile.Id);
            credentials.Delete(machine.Profile.Id);
            Machines.Remove(machine);
            if (SelectedMachine == null || SelectedMachine == machine) SelectedMachine = Machines.FirstOrDefault();
            OnPropertyChanged(nameof(MachineCount));
            Notification = $"Removed {machine.Profile.Name}.";
        });
    });

    [RelayCommand(AllowConcurrentExecutions = true)] private async Task ConnectAsync() => await Guard(async () =>
    {
        var m = RequireMachine();
        m.StartupHandled = true;
        await ConnectMachineAsync(m, showRemoteFiles: true);
    });

    private Task ConnectSavedMachinesAsync(CancellationToken token) => ConnectMachinesAsync(startup: true, token);

    [RelayCommand]
    private async Task ConnectAllAsync()
    {
        manualConnections = ConnectMachinesAsync(startup: false, startupStop.Token);
        await manualConnections;
    }

    private async Task ConnectMachinesAsync(bool startup, CancellationToken token)
    {
        var pending = new Queue<MachineItem>(Machines.Where(machine => !startup || (machine.Profile.ConnectOnStartup && !machine.Profile.UsesSharedBroker)));
        if (pending.Count == 0)
        {
            if (!startup) Notification = "Add a machine before using Connect all.";
            return;
        }
        int ready = 0, unavailable = 0, skipped = 0;
        string startMessage = startup ? "Connecting to saved machines…" : "Connecting to all machines…";
        Notification = startMessage;

        // These workers resume on the UI dispatcher, so dequeuing and updating rows are serialized.
        async Task WorkerAsync()
        {
            while (!token.IsCancellationRequested && pending.TryDequeue(out var machine))
            {
                if (!Machines.Contains(machine) || (startup && machine.StartupHandled)) continue;
                if (!startup && (machine.Busy || machine.InterventionNeeded ||
                    machine.Session is { IsBusy: true } or { RequiresAcknowledgment: true } or { State: ConnectionState.Reconnecting }))
                {
                    skipped++;
                    continue;
                }
                machine.StartupHandled = true;
                try
                {
                    if (machine.Session?.State != ConnectionState.Connected)
                    {
                        if (machine.Profile.UsesSharedBroker) await CheckBrokerAsync(machine, token);
                        else await ConnectMachineAsync(machine, showRemoteFiles: false, token);
                    }
                    if (!machine.Profile.UsesSharedBroker && machine.Profile.UsesSerialFraming && machine.Session?.State != ConnectionState.Connected)
                        unavailable++;
                    else ready++;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    unavailable++;
                    machine.Detail = ex.Message;
                    machine.Status = ex is BrokerBusyException ? "In use on another PC" : "Connection unavailable";
                    Log.Warning("Bulk connection to {MachineId} failed: {Type}", machine.Profile.Id, ex.GetType().Name);
                }
            }
        }

        int workers = Math.Min(4, pending.Count);
        await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => WorkerAsync()));
        if (!token.IsCancellationRequested && Notification == startMessage)
        {
            string summary = $"{(startup ? "Startup connections" : "Connect all")}: {ready} ready, {unavailable} unavailable" +
                (skipped > 0 ? $", {skipped} busy or awaiting acknowledgment." : ".");
            if (unavailable > 0) ShowError(summary);
            else Notification = summary;
        }
    }

    private Task CheckBrokerAsync(MachineItem machine, CancellationToken token) => RunOperationAsync(machine, async operationToken =>
    {
        await CloseNativeSessionAsync(machine);
        machine.Status = "Checking broker access";
        try { await TcpTransport.TestReachabilityAsync(machine.Profile, operationToken); }
        catch (OperationCanceledException) when (!operationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The shared broker did not grant access in time. Check its address and port.");
        }
        machine.Status = "On-demand connection";
        machine.LastConnection = DateTime.Now.ToString("g");
        machine.Detail = "Broker access checked. Send program or Start drip-feed requests a lease.";
    }, token);

    private async Task ConnectMachineAsync(MachineItem m, bool showRemoteFiles, CancellationToken token = default)
    {
        RequireIdle(m);
        if (m.Profile.UsesProgramDirectory)
        {
            await RunOperationAsync(m, operationToken => ProbeProgramServiceAsync(m, operationToken), token);
            if (SelectedMachine == m && CncBrowserVisible)
            {
                if (showRemoteFiles)
                {
                    SelectedTab = ProgramTab;
                    await BrowseCncAsync(m, CncFolder, token);
                }
                else if (SelectedTab == ProgramTab)
                    await Guard(() => BrowseCncAsync(m, CncFolder, token));
            }
            return;
        }
        if (m.Profile.Connection == ConnectionKind.Ftp)
        {
            await BrowseMachineAsync(m, showRemoteFiles ? RemoteDirectory : m.Profile.Ftp.RemoteDirectory, showRemoteFiles, token);
            return;
        }
        try { await RunOperationAsync(m, operationToken => OpenNativeSessionAsync(m, m.Profile, operationToken), token); }
        catch (Exception ex)
        {
            m.Detail = ex.Message;
            if (ex is BrokerBusyException) m.Status = "In use on another PC";
            throw;
        }
    }

    private async Task ProbeProgramServiceAsync(MachineItem machine, CancellationToken token)
    {
        bool matrix = machine.Profile.Connection == ConnectionKind.MazakMatrixFolder;
        machine.Status = matrix ? "Checking HD I/O folder" : "Checking CNC file access";
        try
        {
            await CreateNativeTransfer(machine.Profile).ProbeAsync(token);
            machine.IsConnected = true;
            machine.Status = matrix ? "HD I/O folder available" : "CNC file service available";
            machine.LastConnection = DateTime.Now.ToString("g");
            machine.Detail = matrix ? "Use DATA I/O on the Mazak to import a program from this folder."
                : "Native file service responded. A connection is opened for each program transfer.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            machine.IsConnected = false;
            machine.Status = matrix ? "HD I/O folder unavailable" : "CNC file service unavailable";
            machine.Detail = ex.Message;
            throw new ConnectionAttemptException(machine, ex);
        }
    }

    private async Task OpenNativeSessionAsync(MachineItem machine, MachineProfile profile, CancellationToken token)
    {
        if (machine.Session == null)
        {
            var session = new ConnectionSession(profile, new TransportFactory()) { MonitorPayload = ShouldCaptureSerialBytes(machine) };
            machine.Session = session;
            session.Event += e => QueueCommunicationEvent(machine, e);
            session.Progress += metrics => pendingMetrics[machine.Profile.Id] = metrics;
        }
        machine.Status = "Connecting";
        machine.IsConnected = false;
        machine.Detail = "Opening connection…";
        try
        {
            var session = machine.Session;
            await session.ConnectAsync(token);
            try
            {
                using var waitForReconnect = CancellationTokenSource.CreateLinkedTokenSource(token);
                waitForReconnect.CancelAfter(TimeSpan.FromSeconds(profile.ConnectTimeoutSeconds));
                while (session.State is ConnectionState.Connecting or ConnectionState.Reconnecting)
                    await Task.Delay(75, waitForReconnect.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("The connection did not recover before the connection timeout.");
            }
            RequireAcknowledged(machine);
            if (session.State != ConnectionState.Connected)
                throw new IOException("The endpoint closed the connection before it was ready.");
        }
        catch (BrokerBusyException) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException && ex.Message != InterruptionRequired)
        {
            machine.Status = "Connection unavailable";
            machine.Detail = ex.Message;
            throw new ConnectionAttemptException(machine, ex);
        }
        machine.IsConnected = true;
        machine.Status = "Connected";
        machine.Owner = profile.UsesSharedBroker ? "Lease granted to this workstation" : Environment.MachineName + " / " + Environment.UserName + " (local)";
        machine.Detail = MachineItem.ConnectedDetail;
    }
    [RelayCommand] private async Task DisconnectAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); m.StartupHandled = true;
        await RunOperationAsync(m, _ => CloseNativeSessionAsync(m));
        m.IsConnected = false;
        m.Status = m.Profile.UsesSharedBroker ? "On-demand connection" : "Disconnected"; m.Owner = MachineItem.IdleOwner;
        m.Detail = MachineItem.InitialDetail(m.Profile);
        if (SelectedMachine == m && CncBrowserVisible) ResetCncBrowser();
    });

    private static async Task CloseNativeSessionAsync(MachineItem machine)
    {
        if (machine.Session is not { } session) return;
        await session.DisposeAsync();
        machine.LastSerialSession = SerialMonitorSnapshot.From(session.Flow, session.BytesSent, session.BytesReceived);
        machine.Session = null;
        machine.IsConnected = false;
    }
    [RelayCommand] private async Task ReconnectAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m);
        if (m.Session?.RequiresAcknowledgment == true) throw new InvalidOperationException("Acknowledge the interruption before replacing this connection.");
        await DisconnectAsync(); await ConnectAsync();
    });
    [RelayCommand] private async Task RefreshLegacyPortsAsync() => await Guard(async () =>
    {
        var ports = await Task.Run(() => SerialPort.GetPortNames().Order(StringComparer.OrdinalIgnoreCase).ToArray());
        var machine = SelectedMachine;
        var saved = machine?.LegacyPort;
        LegacyPorts = ports;
        if (machine != null && saved != null && ports.Contains(saved, StringComparer.OrdinalIgnoreCase)) machine.LegacyPort = saved;
    });

    [RelayCommand(AllowConcurrentExecutions = true)] private async Task StartLegacyBridgeAsync() => await Guard(async () =>
    {
        var machine = RequireMachine();
        RequireIdle(machine);
        RequireAcknowledged(machine);
        machine.StartupHandled = true;
        if (machine.Profile.Connection != ConnectionKind.WaveshareTcp) throw new InvalidOperationException("Select a Waveshare TCP profile first.");
        if (machine.LegacyPort is not { Length: > 0 } port || !LegacyPorts.Contains(port, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Select OpenCNC Link's end of an installed virtual COM pair, then click Start passthrough.");

        var bridge = new LegacyComBridge(machine.Profile, port, new TransportFactory()) { MonitorPayload = ShouldCaptureSerialBytes(machine) };
        bridge.Event += e => QueueCommunicationEvent(machine, e);
        store.SetSetting("legacy-com:" + machine.Profile.Id, port);
        store.SetSetting("interrupted:" + machine.Profile.Id, "true");
        machine.Bridge = bridge;
        machine.Status = "Opening legacy bridge";
        machine.LegacyDetail = $"Opening {port} and {machine.Profile.Endpoint}…";
        var started = DateTimeOffset.UtcNow;
        string result = "Bridge stopped";
        CancellationToken operationToken = default;
        try
        {
            await RunOperationAsync(machine, async token =>
            {
                operationToken = token;
                await CloseNativeSessionAsync(machine);
                await bridge.RunAsync(token);
            });
        }
        catch (Exception) when (operationToken.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            result = "Bridge stopped or timed out";
        }
        catch (Exception ex)
        {
            result = "Bridge ended: " + ex.Message;
        }
        finally
        {
            if (bridge.Opened) machine.LastSerialSession = SerialMonitorSnapshot.From(bridge.Flow, bridge.BytesToConverter, bridge.BytesToComPort);
            machine.Bridge = null;
            machine.Owner = MachineItem.IdleOwner;
            machine.InterventionNeeded = bridge.Opened;
            if (!bridge.Opened) store.SetSetting("interrupted:" + machine.Profile.Id, "false");
            machine.Status = bridge.Opened ? "Disconnected" : "Passthrough unavailable";
            machine.Detail = "Connect to transfer a program from OpenCNC Link.";
            machine.LegacyDetail = result;
            if (bridge.Opened)
            {
                await store.RecordAsync(new(Guid.NewGuid(), machine.Profile.Id, machine.Profile.Name, port, started, DateTimeOffset.UtcNow,
                    "Legacy COM", "ClosedUnconfirmed", bridge.BytesToConverter, machine.LegacyDetail, ""));
                await RefreshHistoryAsync();
            }
        }
    });

    [RelayCommand] private async Task StopLegacyBridgeAsync()
    {
        if (SelectedMachine is { Bridge: not null, Cancellation: { } cancel }) await cancel.CancelAsync();
    }
    private bool CanChooseProgram() => SelectedMachine is { } machine &&
        (SelectedTab != DripFeedTab || machine.DripFeed is not { Result: null });

    [RelayCommand(CanExecute = nameof(CanChooseProgram))] private async Task ChooseProgramAsync() => await Guard(async () =>
    {
        var machine = RequireMachine();
        if (PickProgramFile(machine, Application.Current.MainWindow) is { } path) await LoadProgramAsync(machine, path);
    });

    internal string? PickProgramFile(MachineItem machine, Window owner)
    {
        var extensions = machine.Profile.GetProgramExtensions();
        if (extensions.Length == 0) throw new InvalidOperationException($"Set the allowed program extensions in {machine.Profile.Name}'s setup first.");
        var dialog = new OpenFileDialog
        {
            Title = $"Choose program for {machine.Profile.Name}",
            InitialDirectory = ProgramPickerFolder(machine),
            Filter = $"{machine.Profile.Name.Replace('|', ' ')} programs ({string.Join(", ", extensions)})|{string.Join(';', extensions.Select(extension => "*" + extension))}"
        };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }

    internal void ApplyEditorDraft(MachineItem machine, MachineProfile openedProfile, ProgramDocument program, string draft, bool showWorkspace = true)
    {
        if (!Machines.Contains(machine) || machine.Busy || machine.ProgramLoading)
            throw new InvalidOperationException("The machine is busy or unavailable. Your editor tab is still open.");
        if (openedProfile.Connection != machine.Profile.Connection || openedProfile.Program.EncodingName != machine.Profile.Program.EncodingName)
            throw new InvalidOperationException("The machine's connection or program encoding changed. Reopen the file from that machine.");
        if (machine.Document is { } current && current.Path.Equals(program.Path, StringComparison.OrdinalIgnoreCase)
            && current.Inspection.Sha256 != program.Inspection.Sha256)
            throw new InvalidOperationException("A newer copy of this file is open for the machine. Save this draft as a separate copy first.");
        if (machine.Edits.TryGetValue(program.Path, out var pending) && pending.Source.Inspection.Sha256 != program.Inspection.Sha256)
            throw new InvalidOperationException("Another revision has unsaved edits for this machine. Review it before accepting this draft.");
        RequireProgramType(machine.Profile, program.Path);
        program.EncodeEdits(draft);
        bool changedProgram = machine.Document != program;
        machine.Document = program;
        machine.DraftText = draft;
        if (changedProgram) RememberProgram(machine, program);
        if (SelectedMachine == machine) RefreshProgramEditor();
        else if (showWorkspace) SelectedMachine = machine;
        if (showWorkspace) ShowProgramEditor();
        Notification = $"Program ready for review on {machine.Profile.Name}.";
    }
    public Task LoadProgramAsync(string path) => LoadProgramAsync(RequireMachine(), path);

    private async Task LoadProgramAsync(MachineItem machine, string path)
    {
        if (machine.SavingProgram is { } saving) await saving;
        path = Path.GetFullPath(path);
        var profile = machine.Profile;
        RequireProgramType(profile, path);
        int request = ++machine.ProgramLoadVersion;
        machine.ProgramLoading = true;
        if (machine == SelectedMachine) RefreshSendCommands();
        try
        {
            var document = await Task.Run(() => ProgramDocument.OpenAsync(path, profile));
            if (request != machine.ProgramLoadVersion || machine.Profile != profile || !Machines.Contains(machine)) return;
            if (machine.Edits.TryGetValue(path, out var edit) && document.Inspection.Sha256 != edit.Source.Inspection.Sha256)
            {
                if (!ThemedMessageDialog.Confirm(Application.Current.MainWindow, "File changed on disk",
                    $"{path}\n\nThis file has changed since you edited it. Discard the unsaved copy and load the new file?",
                    warning: true, actionLabel: "Discard and reload")) return;
                machine.Edits.Remove(path);
            }
            machine.Document = document;
            RememberProgram(machine, document);
            if (machine != SelectedMachine) return;
            RefreshProgramEditor();
            if (SelectedTab == DripFeedTab) RefreshDripFeed();
            else
            {
                ShowProgramEditor();
                ProgramOpened?.Invoke(this, EventArgs.Empty);
            }
            if (GetProgramTransferIssue(machine) is { } issue)
                ReportError(issue, machine, null, () => GetProgramTransferIssue(machine) == null);
            else Notification = profile.Program.TransformEnabled && !document.IsBinary
                ? "This profile applies its configured transforms to the transfer copy."
                : "";
        }
        finally
        {
            if (request == machine.ProgramLoadVersion)
            {
                machine.ProgramLoading = false;
                if (machine == SelectedMachine) RefreshSendCommands();
            }
        }
    }

    private static void RequireProgramType(MachineProfile profile, string path)
    {
        var extensions = profile.GetProgramExtensions();
        if (extensions.Length == 0) throw new InvalidOperationException($"Set the allowed program extensions in {profile.Name}'s setup first.");
        if (!extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{profile.Name} accepts {string.Join(", ", extensions)}. Choose a matching program.");
    }
    private static string? GetProgramTransferIssue(MachineItem machine) =>
        machine.Document?.GetTransferIssue(machine.Profile) is { } issue
            ? $"Send blocked. {issue}"
            : null;

    private bool HasProgramToSend() => SelectedMachine is { Busy: false, InterventionNeeded: false, ProgramLoading: false, Document: not null } machine
        && GetProgramTransferIssue(machine) == null;
    private bool CanSendProgram() => SelectedTab != DripFeedTab && HasProgramToSend();
    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanSendProgram))] private Task SendAsync() => Guard(() => StartSendAsync(false));
    private async Task StartSendAsync(bool dnc, long? startLine = null)
    {
        var m = RequireMachine(); RequireIdle(m); RequireAcknowledged(m);
        if (m.ProgramLoading || m.Document is not { } document) throw new InvalidOperationException("Open a program for this machine first.");
        var profile = m.Profile;
        RequireProgramType(profile, document.Path);
        if (GetProgramTransferIssue(m) is { } issue) throw new InvalidOperationException(issue);
        bool fileConnection = profile.UsesProgramDirectory || profile.Connection == ConnectionKind.Ftp;
        if (dnc && fileConnection) throw new InvalidOperationException("Use Send program for this file-transfer connection. DNC drip-feed is available on raw serial profiles.");
        if (dnc && !m.Profile.DncCommissioned) throw new InvalidOperationException("DNC requires recorded commissioning for this control and exact connection settings. See the DNC guide.");
        if (startLine != null && (!dnc || !profile.DncLineStartEnabled))
            throw new InvalidOperationException("Selected-line starts must be commissioned and enabled for this machine in its DNC profile settings.");
        if (dnc && !profile.UsesSharedBroker && m.Session?.State != ConnectionState.Connected)
        {
            ReportConnectionError(m, $"Connect to {m.Profile.Name} before starting drip-feed.");
            return;
        }
        m.StartupHandled = true;
        string filename = Path.GetFileName(document.Path);
        string? cncDestination = null;
        if (profile.UsesProgramDirectory)
        {
            if (!m.IsConnected)
            {
                await RunOperationAsync(m, token => ProbeProgramServiceAsync(m, token));
                if (SelectedMachine != m || m.Profile != profile || m.Document != document) return;
            }
            var browser = CreateCncBrowser(m);
            bool fanuc = profile.Connection == ConnectionKind.FanucFocas;
            string initialFolder = string.IsNullOrWhiteSpace(profile.DefaultCncFolder) && !string.IsNullOrWhiteSpace(CncFolder)
                ? CncFolder : PreferredCncFolder(m);
            var picker = new CncDestinationPicker(browser, profile.Name, filename, initialFolder, allowControlFolder: fanuc,
                folderLabel: profile.Connection == ConnectionKind.MazakMatrixFolder ? "HD I/O folder" : "CNC folder",
                savedDefault: profile.DefaultCncFolder, saveDefault: folder => SaveFolderDefaultAsync(m, m.Profile with { DefaultCncFolder = folder }))
                { Owner = Application.Current.MainWindow };
            if (picker.ShowDialog() != true) return;
            cncDestination = picker.DestinationFolder;
            if (cncDestination == null)
            {
                if (!fanuc || !ThemedMessageDialog.Confirm(Application.Current.MainWindow, "FANUC program upload",
                        $"Copy this program to the control's current program folder on {profile.Name}? Verify the O-number and destination at the control.")) return;
            }
            else if (profile.Connection == ConnectionKind.HeidenhainLsv2) Lsv2ProgramTransfer.ProgramPath(cncDestination, filename);
            if (SelectedMachine != m || m.Profile != (profile with { DefaultCncFolder = picker.SavedDefault ?? profile.DefaultCncFolder }) || m.Document != document)
                throw new InvalidOperationException("The machine or selected program changed. Choose the send destination again.");
            RequireIdle(m);
            RequireAcknowledged(m);
        }
        var text = m.DraftText ?? document.Text;
        var remoteDirectory = RemoteDirectory;
        m.Percent = 0;
        m.CurrentProgram = filename;
        m.LatestMetrics = null;
        if (SelectedMachine == m) ShowMetrics(null);
        pendingMetrics.TryRemove(m.Profile.Id, out _);
        var dripFeed = dnc ? new DripFeedRun(filename, startLine) : null;
        if (dripFeed != null) m.DripFeed = dripFeed;
        await RunOperationAsync(m, token => SendOperationAsync(m, document, text, remoteDirectory, cncDestination, dripFeed, token));
        if (cncDestination != null && SelectedMachine == m && SelectedTab == ProgramTab && m.Status == "Program copied")
            await BrowseCncAsync(m, cncDestination);
    }
    private async Task SendOperationAsync(MachineItem m, ProgramDocument document, string text, string remoteDirectory, string? cncDestination, DripFeedRun? dripFeed, CancellationToken token)
    {
        bool dnc = dripFeed != null;
        string source = document.Path;
        bool temporaryLease = false;
        var started = DateTimeOffset.UtcNow; var snapshots = Path.Combine(App.DataDirectory, "snapshots");
        var snapshot = Path.Combine(snapshots, Guid.NewGuid() + ".nc"); string sha = ""; TransferResult? result = null;
        int focasBytesAccepted = 0;
        try
        {
            Directory.CreateDirectory(snapshots);
            var programOptions = m.Profile.Connection == ConnectionKind.FanucFocas ? new ProgramOptions() : m.Profile.Program;
            await Task.Run(() => document.PrepareTransferAsync(snapshot, text, programOptions, token), token);
            var inspection = await ProgramFiles.InspectAsync(snapshot, m.Profile, token); sha = inspection.Sha256; m.ProgramLength = inspection.Length;
            if (dripFeed != null) dripFeed.Length = inspection.Length;
            if (m.Profile.Connection == ConnectionKind.MazakMatrixFolder)
            {
                m.Status = "Copying program to HD I/O folder";
                var adapter = new MatrixFolderTransfer(m.Profile);
                await adapter.UploadToFolderAsync(snapshot, Path.GetFileName(source), cncDestination!, token);
                m.Percent = 100;
                result = new(TransferState.LocalTransmissionComplete, inspection.Length, null,
                    $"Program copied to {cncDestination}. Use DATA I/O on the Mazak to load it.");
            }
            else if (m.Profile.UsesNativeProgramFiles)
            {
                m.Status = "Copying program to CNC";
                var adapter = CreateNativeTransfer(m.Profile);
                if (adapter is FocasProgramTransfer focas)
                {
                    bool startedWrite = false;
                    void MarkFocasWrite()
                    {
                        store.SetSetting("interrupted:" + m.Profile.Id, "true");
                        startedWrite = true;
                    }
                    void RecordFocasBytes(int count) => focasBytesAccepted = count;
                    try
                    {
                        if (cncDestination == null) await focas.UploadToCurrentFolderAsync(snapshot, token, MarkFocasWrite, RecordFocasBytes);
                        else await focas.UploadToMemoryFolderAsync(snapshot, cncDestination, token, MarkFocasWrite, RecordFocasBytes);
                    }
                    finally { if (startedWrite) m.InterventionNeeded = true; }
                }
                else
                {
                    MarkTransferStarted(m);
                    string filename = Path.GetFileName(source);
                    if (cncDestination != null && adapter is Lsv2ProgramTransfer lsv2)
                        await lsv2.UploadToFolderAsync(snapshot, filename, cncDestination, token);
                    else await adapter.UploadAsync(snapshot, filename, token);
                }
                m.Percent = 100;
                string destination = cncDestination ?? "the control's current program folder";
                result = new(TransferState.LocalTransmissionComplete, adapter is FocasProgramTransfer ? focasBytesAccepted : inspection.Length, null,
                    m.Profile.Connection == ConnectionKind.FanucFocas
                        ? $"FANUC accepted the upload to {destination}. Verify the stored O-number and contents at the control."
                        : $"The iTNC accepted the file in {destination} and its size matches. Verify its contents at the control.");
            }
            else if (m.Profile.Connection == ConnectionKind.Ftp)
            {
                var ftp = new FtpAdapter(m.Profile, credentials); var remote = ftp.RemotePath(remoteDirectory, Path.GetFileName(source));
                bool exists;
                m.Status = "Checking FTP destination";
                try
                {
                    exists = await ftp.ExistsAsync(remote, token);
                    m.IsConnected = true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    m.IsConnected = false;
                    throw new ConnectionAttemptException(m, ex);
                }
                bool overwrite = false;
                if (exists) overwrite = ThemedMessageDialog.Confirm(Application.Current.MainWindow, "Confirm CNC overwrite",
                    $"Replace {remote} on {m.Profile.Name}?", warning: true);
                if (exists && !overwrite) return;
                MarkTransferStarted(m);
                m.Status = "FTP uploading"; await ftp.UploadAsync(snapshot, remote, overwrite, new Progress<double>(p => m.Percent = p), token);
                result = new(TransferState.LocalTransmissionComplete, inspection.Length, null, "FTP server accepted the file and SIZE matches. CNC program validity and execution are unconfirmed.");
            }
            else
            {
                await using var input = new FileStream(snapshot, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
                if (dripFeed?.StartLine is { } line)
                {
                    var start = await ProgramLineStart.FindAsync(input, line, m.Profile.Program.EncodingName, token);
                    token.ThrowIfCancellationRequested();
                    if (!ConfirmLineStart(m.Profile, line, start.Preview))
                    {
                        result = new(TransferState.Cancelled, 0, null, "Selected-line start cancelled before transmission.");
                        return;
                    }
                    token.ThrowIfCancellationRequested();
                    dripFeed.Length = m.ProgramLength = inspection.Length - start.Offset;
                }
                if (m.Session?.State != ConnectionState.Connected && (!dnc || m.Profile.UsesSharedBroker))
                {
                    temporaryLease = m.Profile.UsesSharedBroker;
                    if (temporaryLease) await CloseNativeSessionAsync(m);
                    await OpenNativeSessionAsync(m, temporaryLease ? m.Profile with { AutoReconnect = false } : m.Profile, token);
                }
                if (m.Session?.State != ConnectionState.Connected) throw new IOException("The machine disconnected before sending. Connect and try again.");
                token.ThrowIfCancellationRequested();
                MarkTransferStarted(m);
                result = await m.Session.SendAsync(input, dnc, token);
            }
            if (result.State is TransferState.EstimatedSerialDrainComplete or TransferState.LocalTransmissionComplete)
            {
                if (m.Profile.UsesProgramDirectory || m.Profile.Connection == ConnectionKind.Ftp) m.IsConnected = true;
                m.Detail = result.Message;
                Notification = $"{m.Profile.Name}: {result.Message}";
                m.InterventionNeeded = false;
                store.SetSetting("interrupted:" + m.Profile.Id, "false");
            }
            else
            {
                m.Detail = result.State == TransferState.Cancelled ? "Transfer cancelled." : "Transfer stopped before completion.";
                if (result.State == TransferState.Error) ShowError($"{m.Profile.Name}: {result.Message}");
            }
        }
        catch (BrokerBusyException ex)
        {
            m.Status = "In use on another PC";
            m.Detail = ex.Message;
            ReportConnectionError(m, ex.Message);
            if (dnc) result = new(TransferState.Error, 0, null, ex.Message);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            m.Detail = "Transfer cancelled.";
            result = new(TransferState.Cancelled, m.LatestMetrics?.BytesHandedToTransport ?? focasBytesAccepted, null, m.Detail);
        }
        catch (Exception ex)
        {
            m.Detail = ex.Message;
            result = new(token.IsCancellationRequested ? TransferState.Cancelled : TransferState.Error,
                m.LatestMetrics?.BytesHandedToTransport ?? focasBytesAccepted, null, ex.Message);
            throw;
        }
        finally
        {
            if (dripFeed != null)
            {
                ReadPendingMetrics(m);
                if (m.Session?.Flow.Snapshot() is { } flow)
                {
                    dripFeed.LastControl = flow.LastControl;
                    dripFeed.LastControlAt = flow.LastControlAt;
                }
                dripFeed.Result = result;
                RefreshDripFeed();
            }
            if (temporaryLease)
            {
                await CloseNativeSessionAsync(m);
                m.Owner = "No broker lease held";
                if (m.Status != "In use on another PC") m.Status = "On-demand connection";
            }
            if (result != null && m.Profile.Connection == ConnectionKind.Ftp)
                m.Status = result?.State == TransferState.LocalTransmissionComplete ? "FTP available" : "FTP transfer interrupted";
            if (result != null && m.Profile.UsesProgramDirectory)
                m.Status = result.State == TransferState.LocalTransmissionComplete ? "Program copied"
                    : m.Profile.Connection == ConnectionKind.FanucFocas && result.State == TransferState.Error && !m.InterventionNeeded ? "FANUC upload blocked"
                    : m.Profile.Connection == ConnectionKind.MazakMatrixFolder ? "HD I/O copy failed" : "CNC file transfer interrupted";
            if (File.Exists(snapshot)) File.Delete(snapshot);
            string mode = dripFeed?.StartLine is { } startLine ? $"DNC from line {startLine}" : dnc ? "DNC"
                : m.Profile.Connection == ConnectionKind.Ftp ? "FTP upload" : m.Profile.Connection == ConnectionKind.MazakMatrixFolder ? "Mazak HD I/O copy" : m.Profile.UsesNativeProgramFiles ? "Native upload" : "Send";
            if (result != null) await store.RecordAsync(new(Guid.NewGuid(), m.Profile.Id, m.Profile.Name, source, started, DateTimeOffset.UtcNow, mode, result.State.ToString(), result.BytesSent, result.Message, sha));
            await RefreshHistoryAsync();
        }
    }

    private void MarkTransferStarted(MachineItem machine)
    {
        store.SetSetting("interrupted:" + machine.Profile.Id, "true");
        machine.InterventionNeeded = true;
    }
    [RelayCommand(AllowConcurrentExecutions = true)] private async Task ReceiveAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); RequireAcknowledged(m);
        if (m.Profile.UsesProgramDirectory) { await ReceiveNativeProgramAsync(m); return; }
        if (m.Profile.Connection == ConnectionKind.Ftp) throw new InvalidOperationException("Use Remote files to select and download an FTP program.");
        if (m.Session == null) throw new InvalidOperationException("Connect to a TCP/serial machine first.");
        var dialog = new SaveFileDialog { FileName = "received.nc.partial", Filter = "Partial CNC program|*.partial", OverwritePrompt = true };
        if (dialog.ShowDialog() != true) return;
        if (File.Exists(dialog.FileName)) throw new IOException("Choose a new filename to preserve the existing program.");
        var started = DateTimeOffset.UtcNow;
        m.Busy = true; m.Cancellation = new(); var token = m.Cancellation.Token; m.CurrentProgram = Path.GetFileName(dialog.FileName);
        m.InterventionNeeded = true; store.SetSetting("interrupted:" + m.Profile.Id, "true");
        m.RunningOperation = Task.Run(async () => { await using var stream = new FileStream(dialog.FileName, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, true); await m.Session.ReceiveAsync(stream, TimeSpan.FromSeconds(60), token); });
        m.Detail = "Receiving. Start PUNCH at the CNC. Cancel to finish the partial capture.";
        try { await m.RunningOperation; }
        catch (IOException) when (token.IsCancellationRequested) { }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            m.Detail = "Capture stopped. Verify the partial file before using it.";
            m.Busy = false; m.Cancellation.Dispose(); m.Cancellation = null; m.RunningOperation = null;
            var length = File.Exists(dialog.FileName) ? new FileInfo(dialog.FileName).Length : 0;
            await store.RecordAsync(new(Guid.NewGuid(), m.Profile.Id, m.Profile.Name, dialog.FileName, started, DateTimeOffset.UtcNow, "Receive", "PartialCapture", length, "Capture stopped; verify contents and ending before renaming the partial file.", ""));
            await RefreshHistoryAsync();
        }
    });
    private async Task ReceiveNativeProgramAsync(MachineItem machine, CncDirectoryEntry? entry = null)
    {
        bool fanuc = machine.Profile.Connection == ConnectionKind.FanucFocas;
        string folder = string.IsNullOrWhiteSpace(CncFolder) ? PreferredCncFolder(machine) : CncFolder;
        string prompt = machine.Profile.Connection switch
        {
            ConnectionKind.FanucFocas => "Program number, for example O1001",
            ConnectionKind.MazakMatrixFolder => "Program filename in the configured HD I/O folder",
            _ => $"Program filename in {folder}"
        };
        string? target = entry?.Name ?? TextPrompt.Ask("Receive CNC program", prompt, "", "Choose destination…");
        if (string.IsNullOrWhiteSpace(target)) return;
        var dialog = new SaveFileDialog
        {
            FileName = fanuc ? entry == null ? "fanuc-program.nc" : Path.ChangeExtension(entry.Name, ".nc") : Path.GetFileName(target),
            Filter = "All files|*.*",
            InitialDirectory = ProgramPickerFolder(machine)
        };
        if (dialog.ShowDialog() != true) return;
        machine.StartupHandled = true;
        machine.CurrentProgram = target;
        machine.Percent = 0;
        await RunOperationAsync(machine, async token =>
        {
            var started = DateTimeOffset.UtcNow;
            string state = "Error", detail = "Download interrupted. Inspect any partial file before retrying.";
            long count = 0;
            machine.Status = "Receiving CNC program";
            try
            {
                var adapter = CreateNativeTransfer(machine.Profile);
                if (entry != null && adapter is INativeProgramBrowser browser)
                    await browser.DownloadEntryAsync(entry, dialog.FileName, token);
                else if (adapter is Lsv2ProgramTransfer lsv2)
                    await lsv2.DownloadFromFolderAsync(folder, target, dialog.FileName, token);
                else await adapter.DownloadAsync(target, dialog.FileName, token);
                count = new FileInfo(dialog.FileName).Length;
                state = "DownloadComplete";
                detail = "CNC program saved locally.";
                machine.Percent = 100;
                machine.IsConnected = true;
                Notification = detail;
            }
            catch (OperationCanceledException) { state = "Cancelled"; throw; }
            catch (Exception ex) { detail = ex.Message; throw; }
            finally
            {
                machine.Status = state == "DownloadComplete" ? "Program received" : "Download interrupted";
                machine.Detail = detail;
                await store.RecordAsync(new(Guid.NewGuid(), machine.Profile.Id, machine.Profile.Name, dialog.FileName, started, DateTimeOffset.UtcNow,
                    "Native download", state, count, detail, ""));
                await RefreshHistoryAsync();
            }
        });
    }
    [RelayCommand] private void Cancel() => SelectedMachine?.Cancellation?.Cancel();
    [RelayCommand] private void Pause() => SelectedMachine?.Session?.SetManualPause(true);
    [RelayCommand] private void Resume() => SelectedMachine?.Session?.SetManualPause(false);
    [RelayCommand] private async Task AcknowledgeAsync() => await Guard(() =>
    {
        var m = RequireMachine(); RequireIdle(m);
        if (!m.InterventionNeeded && m.Session?.RequiresAcknowledgment != true) return Task.CompletedTask;
        if (m.Session is { RequiresAcknowledgment: true } session) session.AcknowledgeInterruption();
        store.SetSetting("interrupted:" + m.Profile.Id, "false");
        m.InterventionNeeded = false;
        m.Detail = m.Session?.State == ConnectionState.Connected ? MachineItem.ConnectedDetail : "Select a program when ready to transfer.";
        if (Notification == InterruptionRequired) Notification = $"{m.Profile.Name} interruption acknowledged.";
        return Task.CompletedTask;
    });
    [RelayCommand] private async Task TestConnectionAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); if (m.Profile.Connection != ConnectionKind.WaveshareTcp) throw new InvalidOperationException("Reachability test is for raw TCP endpoints only.");
        Notification = await TcpTransport.TestReachabilityAsync(m.Profile, default);
    });
    [RelayCommand] private void DeviceSettings()
    {
        var m = SelectedMachine; if (m == null) return;
        if (m.Profile.Connection != ConnectionKind.WaveshareTcp) { Notification = "Device web settings apply to a Waveshare profile."; return; }
        var host = m.Profile.DeviceWebHost;
        if (string.IsNullOrWhiteSpace(host))
        {
            if (m.Profile.TcpAccess == TcpAccess.SharedBroker)
            {
                Notification = "Set the Waveshare web host in the machine profile to open the converter settings. The data host points to the broker.";
                return;
            }
            host = m.Profile.Host;
        }
        Process.Start(new ProcessStartInfo(new UriBuilder("http", host).Uri.AbsoluteUri) { UseShellExecute = true });
    }
    [RelayCommand] private async Task BrowseRemoteAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); if (m.Profile.Connection != ConnectionKind.Ftp) throw new InvalidOperationException("Select an FTP machine profile to browse its directories.");
        m.StartupHandled = true;
        await BrowseMachineAsync(m, RemoteDirectory, showRemoteFiles: true);
    });

    private Task BrowseMachineAsync(MachineItem machine, string directory, bool showRemoteFiles, CancellationToken token = default) =>
        RunOperationAsync(machine, async operationToken =>
        {
            machine.Status = "Connecting to FTP";
            try
            {
                var files = await new FtpAdapter(machine.Profile, credentials).ListAsync(directory, operationToken);
                machine.IsConnected = true;
                machine.Status = "FTP available";
                machine.Detail = "FTP directory is reachable. FTP opens a connection for each operation.";
                machine.LastConnection = DateTime.Now.ToString("g");
                if (SelectedMachine != machine || RemoteDirectory != directory) return;
                listedFtpFolder = directory;
                RemoteFiles.Clear();
                SelectedRemote = null;
                foreach (var entry in files) RemoteFiles.Add(entry);
                if (showRemoteFiles) SelectedTab = RemoteFilesTab;
            }
            catch (Exception ex)
            {
                machine.IsConnected = false;
                machine.Detail = ex.Message;
                machine.Status = "FTP unavailable";
                if (ex is OperationCanceledException) throw;
                throw new ConnectionAttemptException(machine, ex);
            }
        }, token);
    [RelayCommand] private async Task OpenRemoteFolderAsync() { if (SelectedRemote?.IsDirectory == true) { RemoteDirectory = SelectedRemote.FullPath; await BrowseRemoteAsync(); } }
    [RelayCommand] private async Task RemoteUpAsync() { var parts = RemoteDirectory.TrimEnd('/').Split('/').SkipLast(1); RemoteDirectory = string.Join('/', parts); if (RemoteDirectory.Length == 0) RemoteDirectory = "/"; await BrowseRemoteAsync(); }
    [RelayCommand] private async Task DownloadRemoteAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); var entry = SelectedRemote ?? throw new InvalidOperationException("Select a remote file."); if (entry.IsDirectory) throw new InvalidOperationException("Select a file, not a folder.");
        var dialog = new SaveFileDialog { FileName = Path.GetFileName(entry.Name), Filter = "All files|*.*" }; if (dialog.ShowDialog() != true) return;
        m.CurrentProgram = entry.Name; m.Percent = 0;
        await RunOperationAsync(m, async token =>
        {
            var started = DateTimeOffset.UtcNow; var state = "Error"; var detail = "FTP download interrupted; inspect any partial file."; long bytes = 0;
            try
            {
                m.Status = "FTP downloading";
                await new FtpAdapter(m.Profile, credentials).DownloadAsync(entry.FullPath, dialog.FileName, new Progress<double>(p => m.Percent = p), token);
                state = "DownloadComplete"; bytes = new FileInfo(dialog.FileName).Length; detail = "Download complete; file size verified.";
                Notification = detail; m.Detail = detail;
            }
            catch (OperationCanceledException) { state = "Cancelled"; throw; }
            finally
            {
                m.Status = state == "DownloadComplete" ? "FTP available" : "FTP download interrupted";
                await store.RecordAsync(new(Guid.NewGuid(), m.Profile.Id, m.Profile.Name, dialog.FileName, started, DateTimeOffset.UtcNow, "FTP download", state, bytes, detail, ""));
                await RefreshHistoryAsync();
            }
        });
    });
    [RelayCommand] private async Task DeleteRemoteAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); var entry = SelectedRemote ?? throw new InvalidOperationException("Select a remote file."); if (entry.IsDirectory) throw new InvalidOperationException("Directory deletion is not supported.");
        if (!ThemedMessageDialog.Confirm(Application.Current.MainWindow, "Confirm remote deletion",
                $"Delete {entry.FullPath} from {m.Profile.Name}?", warning: true)) return;
        await RunOperationAsync(m, token => new FtpAdapter(m.Profile, credentials).DeleteAsync(entry.FullPath, true, token));
        if (!shuttingDown && SelectedMachine == m) await BrowseRemoteAsync();
    });
    [RelayCommand] private async Task RenameRemoteAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); var entry = SelectedRemote ?? throw new InvalidOperationException("Select a remote file."); if (entry.IsDirectory) throw new InvalidOperationException("Directory rename is not supported.");
        var name = TextPrompt.Ask("Rename remote file", "New filename", entry.Name); if (name == null) return;
        var ftp = new FtpAdapter(m.Profile, credentials); var destination = ftp.RemotePath(RemoteDirectory, name);
        await RunOperationAsync(m, token => ftp.RenameAsync(entry.FullPath, destination, token));
        if (!shuttingDown && SelectedMachine == m) await BrowseRemoteAsync();
    });
    private static async Task RunOperationAsync(MachineItem machine, Func<CancellationToken, Task> action, CancellationToken token = default)
    {
        RequireIdle(machine); machine.Busy = true; machine.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        try { machine.RunningOperation = action(machine.Cancellation.Token); await machine.RunningOperation; }
        finally { machine.RunningOperation = null; machine.Cancellation.Dispose(); machine.Cancellation = null; machine.Busy = false; }
    }
    [RelayCommand] private async Task ExportProfilesAsync() => await Guard(async () =>
    {
        var dialog = new SaveFileDialog { FileName = "opencnc-profiles.json", Filter = "Profiles|*.json" }; if (dialog.ShowDialog() == true) await File.WriteAllTextAsync(dialog.FileName, ProfileJson.Export(Machines.Select(m => m.Profile)));
        Notification = "Profile export contains no passwords. Credentials stay protected by Windows DPAPI.";
    });
    [RelayCommand] private async Task ImportProfilesAsync() => await Guard(async () =>
    {
        var dialog = new OpenFileDialog { Filter = "Profiles|*.json" }; if (dialog.ShowDialog() != true) return;
        if (new FileInfo(dialog.FileName).Length > 4_000_000) throw new IOException("Profile import exceeds 4 MB.");
        foreach (var source in ProfileJson.Import(await File.ReadAllTextAsync(dialog.FileName)))
        {
            var p = source with { Id = Guid.NewGuid(), DncCommissioned = false, DncLineStartEnabled = false }; await store.SaveAsync(p); Machines.Add(new(p));
        }
        OnPropertyChanged(nameof(MachineCount)); SelectedMachine ??= Machines.FirstOrDefault(); Notification = "Profiles imported as new machines. DNC commissioning must be confirmed locally; passwords were not imported.";
    });
    [RelayCommand] private async Task ExportLogsAsync() => await Guard(async () =>
    {
        var dialog = new SaveFileDialog { FileName = "opencnc-diagnostics.json", Filter = "Diagnostics|*.json" }; if (dialog.ShowDialog() != true) return;
        // Export state/events only. Never export credentials, FTP protocol conversations, usernames, or raw payloads.
        var redacted = Logs.Select(l => new { l.Time, l.Machine, l.Kind, Message = l.Kind is "TX" or "RX" ? "Byte activity (payload omitted)" : l.Message });
        await File.WriteAllTextAsync(dialog.FileName, JsonSerializer.Serialize(redacted, new JsonSerializerOptions { WriteIndented = true })); Notification = "Diagnostic export saved. Payloads and credentials are excluded.";
    });
    [RelayCommand] private async Task RefreshHistoryAsync()
    {
        var records = await store.HistoryAsync(); History.Clear(); foreach (var h in records) History.Add(h);
    }
    [RelayCommand] private void ToggleTheme() { var next = Theme.Current == "dark" ? "light" : "dark"; Theme.Apply(next); store.SetSetting("theme", next); }
    [RelayCommand] private void ToggleMode() => AdvancedMode = !AdvancedMode;
    [RelayCommand] private void Settings() => _ = Guard(() =>
    {
        var startup = new StartupSettings(ConnectAtLaunch, store.GetSetting(FocasLibrarySetting)) { Owner = Application.Current.MainWindow };
        if (startup.ShowDialog() == true)
        {
            ConnectAtLaunch = startup.ConnectAtLaunch;
            store.SetSetting("connect-at-launch", ConnectAtLaunch ? "true" : "false");
            store.SetSetting(FocasLibrarySetting, startup.FocasLibraryPath);
        }
        return Task.CompletedTask;
    });
    [RelayCommand] private void About() => ThemedMessageDialog.ShowNotice(Application.Current.MainWindow, "About OpenCNC Link",
        $"OpenCNC Link {AppVersion} · MIT license\n\n" + Disclaimer.Text);
    private void Tick()
    {
        if (shuttingDown) return;
        for (int i = 0; i < 200 && pendingEvents.TryDequeue(out var next); i++)
        {
            var e = next.Event;
            var row = new LogEntry(e.Time.ToLocalTime().ToString("HH:mm:ss.fff"), next.Machine.Profile.Name, e.Kind, e.Message, e.Hex ?? "", e.Ascii ?? "", next.Machine.Profile.Id, e.PayloadLength);
            Logs.Insert(0, row);
            RecordSerialSample(next.Machine, row);
            if (Logs.Count > 500) Logs.RemoveAt(Logs.Count - 1);
            if (e.Kind is not ("TX" or "RX")) Log.Information("Machine {MachineId} {Kind}: {Message}", next.Machine.Profile.Id, e.Kind, e.Message);
            else Log.Debug("Machine {MachineId} {Kind}: {Message}", next.Machine.Profile.Id, e.Kind, e.Message);
        }
        foreach (var m in Machines)
        {
            if (m.Profile.UsesSerialFraming)
                m.IsConnected = m.Bridge?.Opened == true || m.Session?.State == ConnectionState.Connected;
            if (m.Bridge is { Opened: true } bridge)
            {
                m.Status = bridge.Flow.Blocked ? bridge.Flow.State.ToString() : "COM passthrough active";
                m.Owner = m.Profile.TcpAccess == TcpAccess.SharedBroker ? "Broker lease granted to this workstation" : "Legacy bridge on this PC";
                m.LegacyDetail = $"Bridge active · {bridge.BytesToConverter:N0} B to TCP · {bridge.BytesToComPort:N0} B to COM. Open the paired port in your legacy software.";
            }
            if (m.Session is { } s)
            {
                if (s.State is not (ConnectionState.Error or ConnectionState.Disconnected) || m.Status is not ("In use on another PC" or "Connection unavailable"))
                    m.Status = s.IsBusy ? s.Flow.State.ToString() : s.State == ConnectionState.TransferInterrupted ? "Transfer stopped" : s.State.ToString();
                m.LastConnection = s.LastConnected?.ToLocalTime().ToString("g") ?? "Never";
                if (m.Profile.Connection == ConnectionKind.WaveshareTcp && m.Profile.TcpAccess == TcpAccess.SharedBroker)
                    m.Owner = s.State is ConnectionState.Connected ? "Lease granted to this workstation" : "No confirmed broker lease";
            }
            ReadPendingMetrics(m);
        }
        ClearResolvedError();
        RefreshDripFeed();
        RefreshSerialMonitor();
        RefreshDiagnostics();
    }
    private void ReadPendingMetrics(MachineItem machine)
    {
        if (!pendingMetrics.TryRemove(machine.Profile.Id, out var metrics)) return;
        machine.LatestMetrics = metrics;
        if (machine.DripFeed is { Result: null } dripFeed) dripFeed.Metrics = metrics;
        if (machine.HasActiveProgram)
        {
            machine.Detail = metrics.Message;
            machine.Percent = machine.ProgramLength > 0 ? metrics.BytesHandedToTransport * 100d / machine.ProgramLength : 0;
        }
        if (machine == SelectedMachine) ShowMetrics(metrics);
    }
    private void ShowMetrics(TransferMetrics? metrics)
    {
        HasTransferMetrics = metrics != null;
        double backlog = metrics?.EstimatedBufferedBytes ?? 0;
        ByteSummary = $"{metrics?.BytesHandedToTransport ?? 0:N0} B accepted locally";
        RateSummary = metrics == null ? "0 B/s" : $"{metrics.BytesPerSecond:N0} B/s average";
        BacklogSummary = double.IsNaN(backlog) ? "Unknown backlog" : $"{backlog:N0} B estimated";
    }
    public ValueTask DisposeAsync() => new(shutdownTask ??= ShutdownAsync());

    private async Task ShutdownAsync()
    {
        shuttingDown = true; timer.Stop(); libraryScan.Cancel(); startupStop.Cancel();
        var machines = Machines.ToArray();
        foreach (var m in machines) m.Cancellation?.Cancel();
        foreach (var m in machines)
        {
            if (m.RunningOperation != null) try { await m.RunningOperation; } catch { }
            if (m.Session != null) await m.Session.DisposeAsync();
        }
        if (startupConnections != null) await startupConnections;
        if (manualConnections != null) await manualConnections;
        startupStop.Dispose();
        libraryScan.Dispose();
    }
}

