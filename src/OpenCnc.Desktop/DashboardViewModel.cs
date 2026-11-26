using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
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
    [ObservableProperty] private MachineProfile profile = profile;
    [ObservableProperty] private string status = profile.UsesSharedBroker ? "On-demand connection" : "Disconnected";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasActiveProgram))] private string? currentProgram;
    [ObservableProperty] private string lastConnection = "Never";
    [ObservableProperty] private string lastTransfer = "Never";
    [ObservableProperty] private double percent;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasActiveProgram), nameof(ShowInterruption))] private bool busy;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowInterruption))] private bool interventionNeeded;
    [ObservableProperty] private string owner = "Unowned locally";
    [ObservableProperty] private string detail = profile.UsesSharedBroker ? "Send program requests access from the shared broker." : "Connect to begin. Transport connectivity does not confirm CNC readiness.";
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
    public string? DraftText { get; set; }
    public int ProgramLoadVersion { get; set; }
    public bool ProgramLoading { get; set; }
    public bool HasActiveProgram => Busy && CurrentProgram != null;
    public bool ShowInterruption => !Busy && InterventionNeeded;

    partial void OnBusyChanged(bool value)
    {
        if (value) return;
        CurrentProgram = null;
        Percent = 0;
    }
}
public record LibraryEntry(string Name, string FullPath, long Size, DateTime Modified);
public record LogEntry(string Time, string Machine, string Kind, string Message, string Hex, string Ascii);

public partial class DashboardViewModel : ObservableObject, IAsyncDisposable
{
    private const string InterruptionRequired = "Check the CNC and converter queues, then acknowledge the interruption on this machine.";
    private readonly SqliteStore store = new(Path.Combine(App.DataDirectory, "opencnc.db"));
    private readonly DpapiCredentialStore credentials = new(Path.Combine(App.DataDirectory, "credentials"));
    private readonly ConcurrentQueue<(MachineItem Machine, CommunicationEvent Event)> pendingEvents = new();
    private readonly ConcurrentDictionary<Guid, TransferMetrics> pendingMetrics = new();
    private readonly DispatcherTimer timer;
    private readonly Queue<double> speeds = new();
    private CancellationTokenSource libraryScan = new();
    private readonly CancellationTokenSource startupStop = new();
    private Task? startupConnections;
    private bool shuttingDown;
    public ObservableCollection<MachineItem> Machines { get; } = [];
    public ObservableCollection<LibraryEntry> Programs { get; } = [];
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
    [ObservableProperty] private string programPath = "";
    [ObservableProperty] private string programText = "";
    [ObservableProperty] private bool programReadOnly = true;
    [ObservableProperty] private string programEditorStatus = "Select a machine and open a program.";
    [ObservableProperty] private string programSummary = "";
    [ObservableProperty] private string notification = "Experimental release · hardware commissioning required before DNC use.";
    [ObservableProperty] private string remoteDirectory = "/";
    [ObservableProperty] private string diagnostics = "Select a machine to inspect its connection.";
    [ObservableProperty] private string byteSummary = "0 B accepted locally";
    [ObservableProperty] private string rateSummary = "0 B/s";
    [ObservableProperty] private string backlogSummary = "0 B estimated";
    [ObservableProperty] private string elapsedSummary = "00:00";
    [ObservableProperty] private PointCollection graphPoints = new();
    [ObservableProperty] private bool monitorPayload;
    [ObservableProperty] private bool groupMachines = true;
    [ObservableProperty] private int selectedTab;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BasicMode), nameof(RemoteFilesVisible), nameof(ComPassthroughVisible), nameof(ModeSwitchLabel))] private bool advancedMode;
    [ObservableProperty] private bool connectAtLaunch = true;
    public bool BasicMode => !AdvancedMode;
    public string ModeSwitchLabel => AdvancedMode ? "Switch to Basic" : "Switch to Advanced";
    public bool RemoteFilesVisible => AdvancedMode || SelectedMachine?.Profile.Connection == ConnectionKind.Ftp;
    public bool ComPassthroughVisible => AdvancedMode || SelectedMachine?.Profile.Connection == ConnectionKind.WaveshareTcp;
    public string MachineCount => $"{Machines.Count} machines configured";
    public string VersionLabel => $"v{AppVersion} · EXPERIMENTAL";
    private static string AppVersion => typeof(DashboardViewModel).Assembly.GetName().Version!.ToString(3);
    public DashboardViewModel()
    {
        MachineView = CollectionViewSource.GetDefaultView(Machines);
        MachineView.Filter = item => item is MachineItem m && $"{m.Profile.Name} {m.Profile.Manufacturer} {m.Profile.Model} {m.Profile.Group}".Contains(MachineSearch, StringComparison.OrdinalIgnoreCase);
        ProgramView = CollectionViewSource.GetDefaultView(Programs);
        ProgramView.Filter = item => item is LibraryEntry p && p.Name.Contains(ProgramSearch, StringComparison.OrdinalIgnoreCase);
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
        if (Machines.Count == 0) Notification = "Welcome. Add a machine profile or use Add simulator profile to test without hardware.";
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
        if (oldValue != null) oldValue.PropertyChanged -= OnSelectedMachinePropertyChanged;
        if (newValue != null) newValue.PropertyChanged += OnSelectedMachinePropertyChanged;
        ResetFocasBrowser();
        RefreshProgramEditor();
        OnPropertyChanged(nameof(RemoteFilesVisible));
        OnPropertyChanged(nameof(ComPassthroughVisible));
        KeepSelectedTabVisible();
        if (newValue == null) return;
        LibraryPath = newValue.Profile.LibraryPath; RemoteDirectory = newValue.Profile.Ftp.RemoteDirectory; RemoteFiles.Clear(); SelectedRemote = null;
        speeds.Clear(); GraphPoints = new(); if (newValue.LatestMetrics != null) ShowMetrics(newValue.LatestMetrics);
        else { ByteSummary = "0 B accepted locally"; RateSummary = "0 B/s"; BacklogSummary = "0 B estimated"; ElapsedSummary = "00:00"; }
        if (newValue.Session != null) newValue.Session.MonitorPayload = MonitorPayload;
        _ = Guard(ScanLibraryAsync);
    }
    private void OnSelectedMachinePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MachineItem.Busy) or nameof(MachineItem.InterventionNeeded)) RefreshSendCommands();
    }

    private void RefreshSendCommands()
    {
        SendCommand.NotifyCanExecuteChanged();
        DripFeedCommand.NotifyCanExecuteChanged();
        RefreshFocasCommands();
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
            ProgramSummary = $"Source · {inspection.ProgramNumber ?? "No O-number"} · {inspection.Length:N0} bytes · SHA-256 {inspection.Sha256[..12]}…\n" + string.Join(" ", inspection.Warnings);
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
        ProgramEditorStatus = SelectedMachine switch
        {
            { Document: { } document } => document.ReadOnlyReason ?? (document.HasEdits(ProgramText) ? "Edited copy will be sent. The source file is unchanged." : "Edit here to change the transfer copy."),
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
        if ((SelectedTab == 1 && !RemoteFilesVisible) ||
            (SelectedTab is >= 2 and <= 4 && !AdvancedMode) ||
            (SelectedTab == 5 && !ComPassthroughVisible) ||
            (SelectedTab == FocasTab && !FocasBrowserVisible)) SelectedTab = 0;
    }
    partial void OnSelectedProgramChanged(LibraryEntry? value) { if (value != null) _ = Guard(() => LoadProgramAsync(value.FullPath)); }
    partial void OnMonitorPayloadChanged(bool value) { foreach (var m in Machines) if (m.Session != null) m.Session.MonitorPayload = value; }
    private async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { Notification = "Operation cancelled. Inspect any partial transfer before retrying."; }
        catch (Exception ex) { Notification = ex.Message; Log.Warning("Operator action failed: {Type}", ex.GetType().Name); }
    }
    private MachineItem RequireMachine() => SelectedMachine ?? throw new InvalidOperationException("Select or add a machine first.");
    private static void RequireIdle(MachineItem m) { if (m.Busy || m.Session?.IsBusy == true) throw new InvalidOperationException("This machine already has an active operation."); }
    private static void RequireAcknowledged(MachineItem m) { if (m.InterventionNeeded || m.Session?.RequiresAcknowledgment == true) throw new InvalidOperationException(InterruptionRequired); }
    [RelayCommand] private void AddMachine()
    {
        var editor = new ProfileEditor(new MachineProfile()) { Owner = Application.Current.MainWindow };
        if (editor.ShowDialog() == true) _ = Guard(async () => { await store.SaveAsync(editor.Profile); credentials.Save(editor.Profile.Id, editor.Password); var row = new MachineItem(editor.Profile); Machines.Add(row); SelectedMachine = row; OnPropertyChanged(nameof(MachineCount)); });
    }
    [RelayCommand] private async Task AddSimulatorAsync() => await Guard(async () =>
    {
        var profile = new MachineProfile { Name = "Loopback simulator", Manufacturer = "OpenCNC", Model = "Finite-buffer test receiver", Group = "Simulation", Host = "127.0.0.1", DncCommissioned = true, CommissioningNotes = "Simulator only; not a hardware validation.", Pacing = new() { WaitForInitialXon = false }, OwnershipNote = "Local simulator, no physical CNC attached." };
        await store.SaveAsync(profile); var row = new MachineItem(profile); Machines.Add(row); SelectedMachine = row; OnPropertyChanged(nameof(MachineCount));
        Notification = "Simulator profile added. Start OpenCnc.Simulator.exe, then Connect. No server was started automatically.";
    });
    [RelayCommand] private async Task EditMachineAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); RequireAcknowledged(m);
        m.StartupHandled = true;
        if (m.Session != null) { await m.Session.DisposeAsync(); m.Session = null; }
        m.Status = m.Profile.UsesSharedBroker ? "On-demand connection" : "Disconnected"; m.Owner = "Unowned locally";
        var editor = new ProfileEditor(m.Profile, credentials.Load(m.Profile.Id)) { Owner = Application.Current.MainWindow };
        if (editor.ShowDialog() != true) return;
        await store.SaveAsync(editor.Profile); credentials.Save(editor.Profile.Id, editor.Password); m.Profile = editor.Profile;
        m.Status = m.Profile.UsesSharedBroker ? "On-demand connection" : "Disconnected"; MachineView.Refresh();
        if (m.Document is { } document && !m.Profile.AllowsProgramFile(document.Path))
        {
            m.Document = null;
            m.DraftText = null;
        }
        if (m == SelectedMachine)
        {
            ResetFocasBrowser();
            RefreshProgramEditor();
            LibraryPath = m.Profile.LibraryPath;
            await ScanLibraryAsync();
        }
        OnPropertyChanged(nameof(RemoteFilesVisible));
        OnPropertyChanged(nameof(ComPassthroughVisible));
        KeepSelectedTabVisible();
    });
    [RelayCommand] private async Task DuplicateMachineAsync() => await Guard(async () =>
    {
        var p = RequireMachine().Profile with { Id = Guid.NewGuid(), Name = RequireMachine().Profile.Name + " copy", DncCommissioned = false };
        await store.SaveAsync(p); var row = new MachineItem(p); Machines.Add(row); SelectedMachine = row; OnPropertyChanged(nameof(MachineCount));
    });
    [RelayCommand] private async Task RemoveMachineAsync() => await Guard(async () =>
    {
        var machine = RequireMachine();
        RequireIdle(machine);
        machine.StartupHandled = true;
        bool interrupted = machine.InterventionNeeded || machine.Session?.RequiresAcknowledgment == true;
        string confirmation = $"Remove profile {machine.Profile.Name}? Transfer history will remain.";
        if (interrupted) confirmation += "\n\nAn earlier operation was interrupted. Inspect any attached CNC and converter queues before confirming removal.";
        if (MessageBox.Show(confirmation, "Remove machine", MessageBoxButton.YesNo,
            interrupted ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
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

    private async Task ConnectSavedMachinesAsync(CancellationToken token)
    {
        var pending = new Queue<MachineItem>(Machines.Where(machine => machine.Profile.ConnectOnStartup && !machine.Profile.UsesSharedBroker));
        if (pending.Count == 0) return;
        int ready = 0, unavailable = 0;
        const string startMessage = "Connecting to saved machines…";
        Notification = startMessage;

        // These workers resume on the UI dispatcher, so dequeuing and updating rows are serialized.
        async Task WorkerAsync()
        {
            while (!token.IsCancellationRequested && pending.TryDequeue(out var machine))
            {
                if (machine.StartupHandled || !Machines.Contains(machine)) continue;
                machine.StartupHandled = true;
                try { await ConnectMachineAsync(machine, showRemoteFiles: false, token); ready++; }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    unavailable++;
                    machine.Detail = ex.Message;
                    machine.Status = ex is BrokerBusyException ? "In use on another PC" : "Connection unavailable";
                    Log.Warning("Startup connection to {MachineId} failed: {Type}", machine.Profile.Id, ex.GetType().Name);
                }
            }
        }

        int workers = Math.Min(4, pending.Count);
        await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => WorkerAsync()));
        if (!token.IsCancellationRequested && Notification == startMessage)
        {
            Notification = unavailable == 0
                ? $"Startup connections ready: {ready}."
                : $"Startup connections ready: {ready}. Unavailable: {unavailable}. Select a machine for details.";
        }
    }

    private async Task ConnectMachineAsync(MachineItem m, bool showRemoteFiles, CancellationToken token = default)
    {
        RequireIdle(m);
        if (m.Profile.UsesNativeProgramFiles)
        {
            await RunOperationAsync(m, async operationToken =>
            {
                m.Status = "Checking CNC file access";
                try
                {
                    await CreateNativeTransfer(m.Profile).ProbeAsync(operationToken);
                    m.Status = "CNC file service available";
                    m.LastConnection = DateTime.Now.ToString("g");
                    m.Detail = "Native file service responded. A connection is opened for each program transfer.";
                }
                catch (Exception ex)
                {
                    m.Status = "CNC file service unavailable";
                    m.Detail = ex.Message;
                    throw;
                }
            }, token);
            if (showRemoteFiles && SelectedMachine == m && FocasBrowserVisible)
            {
                SelectedTab = FocasTab;
                await BrowseFocasAsync(m, FocasFolder);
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

    private async Task OpenNativeSessionAsync(MachineItem machine, MachineProfile profile, CancellationToken token)
    {
        if (machine.Session == null)
        {
            var session = new ConnectionSession(profile, new TransportFactory()) { MonitorPayload = MonitorPayload };
            machine.Session = session;
            session.Event += e => { pendingEvents.Enqueue((machine, e)); while (pendingEvents.Count > 2000) pendingEvents.TryDequeue(out _); };
            session.Progress += metrics => pendingMetrics[machine.Profile.Id] = metrics;
        }
        machine.Status = "Connecting";
        machine.Detail = "Opening connection…";
        await machine.Session.ConnectAsync(token);
        machine.Owner = profile.UsesSharedBroker ? "Lease granted to this workstation" : Environment.MachineName + " / " + Environment.UserName + " (local)";
        machine.Detail = "Connected. Select a program to transfer.";
    }
    [RelayCommand] private async Task DisconnectAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); RequireIdle(m); m.StartupHandled = true;
        await RunOperationAsync(m, _ => CloseNativeSessionAsync(m));
        m.Status = m.Profile.UsesSharedBroker ? "On-demand connection" : "Disconnected"; m.Owner = "Unowned locally";
        m.Detail = m.Profile.UsesSharedBroker ? "Send program requests access from the shared broker." : "Connect to begin. Transport connectivity does not confirm CNC readiness.";
    });

    private static async Task CloseNativeSessionAsync(MachineItem machine)
    {
        if (machine.Session is not { } session) return;
        await session.DisposeAsync();
        machine.Session = null;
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

        var bridge = new LegacyComBridge(machine.Profile, port, new TransportFactory());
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
            machine.Bridge = null;
            machine.Owner = "Unowned locally";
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
    [RelayCommand] private async Task ChooseProgramAsync() => await Guard(async () =>
    {
        var machine = RequireMachine();
        var extensions = machine.Profile.GetProgramExtensions();
        if (extensions.Length == 0) throw new InvalidOperationException($"Set the allowed program extensions in {machine.Profile.Name}'s setup first.");
        var dialog = new OpenFileDialog { Filter = $"{machine.Profile.Name.Replace('|', ' ')} programs ({string.Join(", ", extensions)})|{string.Join(';', extensions.Select(extension => "*" + extension))}" };
        if (dialog.ShowDialog() == true) await LoadProgramAsync(machine, dialog.FileName);
    });
    public Task LoadProgramAsync(string path) => LoadProgramAsync(RequireMachine(), path);

    private async Task LoadProgramAsync(MachineItem machine, string path)
    {
        var profile = machine.Profile;
        RequireProgramType(profile, path);
        int request = ++machine.ProgramLoadVersion;
        machine.ProgramLoading = true;
        if (machine == SelectedMachine) RefreshSendCommands();
        try
        {
            var document = await Task.Run(() => ProgramDocument.OpenAsync(path, profile));
            if (request != machine.ProgramLoadVersion || machine.Profile != profile || !Machines.Contains(machine)) return;
            machine.Document = document;
            machine.DraftText = document.Text;
            if (machine != SelectedMachine) return;
            RefreshProgramEditor();
            Notification = profile.Program.TransformEnabled ? "This profile applies its configured transforms to the transfer copy." : $"Program opened for {profile.Name}.";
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
    [RelayCommand] private async Task ChooseLibraryAsync() => await Guard(async () =>
    {
        var m = RequireMachine(); var dialog = new OpenFolderDialog { Title = "Select local or network CNC program library" };
        if (dialog.ShowDialog() != true) return;
        LibraryPath = dialog.FolderName; m.Profile = m.Profile with { LibraryPath = LibraryPath }; await store.SaveAsync(m.Profile); await ScanLibraryAsync();
    });
    [RelayCommand] private async Task RefreshLibraryAsync() => await Guard(ScanLibraryAsync);
    private async Task ScanLibraryAsync()
    {
        libraryScan.Cancel(); libraryScan.Dispose(); libraryScan = new(); var token = libraryScan.Token;
        var path = LibraryPath; Programs.Clear(); if (string.IsNullOrWhiteSpace(path)) return;
        var extensions = (SelectedMachine?.Profile.GetProgramExtensions() ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = await Task.Run(() => Directory.EnumerateFiles(path).Where(f => extensions.Contains(Path.GetExtension(f))).Take(5000).Select(f => { token.ThrowIfCancellationRequested(); var info = new FileInfo(f); return new LibraryEntry(info.Name, info.FullName, info.Length, info.LastWriteTime); }).OrderBy(f => f.Name).ToArray(), token);
        if (token.IsCancellationRequested) return; foreach (var file in files) Programs.Add(file);
    }
    private bool CanSendProgram() => SelectedMachine is { Busy: false, InterventionNeeded: false, ProgramLoading: false, Document: not null };
    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanSendProgram))] private Task SendAsync() => Guard(() => StartSendAsync(false));
    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanSendProgram))] private Task DripFeedAsync() => Guard(() => StartSendAsync(true));
    private async Task StartSendAsync(bool dnc, string? focasDestination = null)
    {
        var m = RequireMachine(); RequireIdle(m); RequireAcknowledged(m);
        if (m.ProgramLoading || m.Document is not { } document) throw new InvalidOperationException("Open a program for this machine first.");
        RequireProgramType(m.Profile, document.Path);
        bool fileConnection = m.Profile.UsesNativeProgramFiles || m.Profile.Connection == ConnectionKind.Ftp;
        if (dnc && fileConnection) throw new InvalidOperationException("Use Send program for this file-transfer connection. DNC drip-feed is available on raw serial profiles.");
        if (dnc && !m.Profile.DncCommissioned) throw new InvalidOperationException("DNC requires recorded commissioning for this control and exact connection settings. See the DNC guide.");
        if (!fileConnection && !m.Profile.UsesSharedBroker && m.Session?.State != ConnectionState.Connected) throw new InvalidOperationException("Connect before sending.");
        if (m.Profile.Connection == ConnectionKind.FanucFocas)
        {
            string target = focasDestination ?? "the control's current program folder";
            if (MessageBox.Show($"Copy this program to {target} on {m.Profile.Name}? Verify the O-number and confirm the control is ready for a file transfer.", "FANUC program upload", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        var text = m.DraftText ?? document.Text;
        var remoteDirectory = RemoteDirectory;
        m.Percent = 0;
        m.CurrentProgram = Path.GetFileName(document.Path);
        m.LatestMetrics = null;
        await RunOperationAsync(m, token => SendOperationAsync(m, document, text, remoteDirectory, focasDestination, dnc, token));
    }
    private async Task SendOperationAsync(MachineItem m, ProgramDocument document, string text, string remoteDirectory, string? focasDestination, bool dnc, CancellationToken token)
    {
        string source = document.Path;
        bool temporaryLease = false;
        var started = DateTimeOffset.UtcNow; var snapshots = Path.Combine(App.DataDirectory, "snapshots"); Directory.CreateDirectory(snapshots);
        var snapshot = Path.Combine(snapshots, Guid.NewGuid() + ".nc"); string sha = ""; TransferResult? result = null;
        try
        {
            await Task.Run(() => document.PrepareTransferAsync(snapshot, text, m.Profile.Program, token), token);
            var inspection = await ProgramFiles.InspectAsync(snapshot, m.Profile, token); sha = inspection.Sha256; m.ProgramLength = inspection.Length;
            if (m.Profile.UsesNativeProgramFiles)
            {
                m.Status = "Copying program to CNC";
                var adapter = CreateNativeTransfer(m.Profile);
                if (focasDestination != null && adapter is FocasProgramTransfer focas)
                {
                    bool startedWrite = false;
                    try
                    {
                        await focas.UploadToMemoryFolderAsync(snapshot, focasDestination, token, () =>
                        {
                            store.SetSetting("interrupted:" + m.Profile.Id, "true");
                            startedWrite = true;
                        });
                    }
                    finally { if (startedWrite) m.InterventionNeeded = true; }
                }
                else
                {
                    MarkTransferStarted(m);
                    await adapter.UploadAsync(snapshot, Path.GetFileName(source), token);
                }
                m.Percent = 100;
                result = new(TransferState.LocalTransmissionComplete, inspection.Length, null,
                    m.Profile.Connection == ConnectionKind.FanucFocas
                        ? "FANUC accepted the program upload. Verify the stored O-number and contents at the control."
                        : "The iTNC accepted the file and its size matches. Verify its contents at the control.");
            }
            else if (m.Profile.Connection == ConnectionKind.Ftp)
            {
                var ftp = new FtpAdapter(m.Profile, credentials); var remote = ftp.RemotePath(remoteDirectory, Path.GetFileName(source));
                var exists = await ftp.ExistsAsync(remote, token); bool overwrite = false;
                if (exists) overwrite = MessageBox.Show($"Replace {remote} on {m.Profile.Name}?", "Confirm CNC overwrite", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
                if (exists && !overwrite) return;
                MarkTransferStarted(m);
                m.Status = "FTP uploading"; await ftp.UploadAsync(snapshot, remote, overwrite, new Progress<double>(p => m.Percent = p), token);
                result = new(TransferState.LocalTransmissionComplete, inspection.Length, null, "FTP server accepted the file and SIZE matches. CNC program validity and execution are unconfirmed.");
            }
            else
            {
                if (m.Profile.UsesSharedBroker && m.Session?.State != ConnectionState.Connected)
                {
                    await CloseNativeSessionAsync(m);
                    temporaryLease = true;
                    await OpenNativeSessionAsync(m, m.Profile with { AutoReconnect = false }, token);
                }
                await using var input = new FileStream(snapshot, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);
                if (m.Session?.State != ConnectionState.Connected) throw new IOException("The machine disconnected before sending. Connect and try again.");
                MarkTransferStarted(m);
                result = await m.Session.SendAsync(input, dnc, token);
            }
            if (result.State is TransferState.EstimatedSerialDrainComplete or TransferState.LocalTransmissionComplete)
            {
                m.Detail = result.Message;
                Notification = $"{m.Profile.Name}: {result.Message}";
                m.LastTransfer = DateTime.Now.ToString("g") + " (unconfirmed)";
                m.InterventionNeeded = false;
                store.SetSetting("interrupted:" + m.Profile.Id, "false");
            }
            else m.Detail = result.State == TransferState.Cancelled ? "Transfer cancelled." : "Transfer stopped before completion.";
        }
        catch (BrokerBusyException ex)
        {
            m.Status = "In use on another PC";
            m.Detail = ex.Message;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            m.Detail = "Transfer cancelled.";
            result = new(TransferState.Cancelled, m.LatestMetrics?.BytesHandedToTransport ?? 0, null, m.Detail);
        }
        catch (Exception ex) { result = new(token.IsCancellationRequested ? TransferState.Cancelled : TransferState.Error, m.LatestMetrics?.BytesHandedToTransport ?? 0, null, ex.Message); throw; }
        finally
        {
            if (temporaryLease)
            {
                await CloseNativeSessionAsync(m);
                m.Owner = "No broker lease held";
                if (m.Status != "In use on another PC") m.Status = "On-demand connection";
            }
            if (result != null && m.Profile.Connection == ConnectionKind.Ftp)
                m.Status = result?.State == TransferState.LocalTransmissionComplete ? "FTP available" : "FTP transfer interrupted";
            if (result != null && m.Profile.UsesNativeProgramFiles)
                m.Status = result?.State == TransferState.LocalTransmissionComplete ? "Program copied" : "CNC file transfer interrupted";
            if (File.Exists(snapshot)) File.Delete(snapshot);
            if (result != null) await store.RecordAsync(new(Guid.NewGuid(), m.Profile.Id, m.Profile.Name, source, started, DateTimeOffset.UtcNow, dnc ? "DNC" : m.Profile.Connection == ConnectionKind.Ftp ? "FTP upload" : m.Profile.UsesNativeProgramFiles ? "Native upload" : "Send", result.State.ToString(), result.BytesSent, result.Message, sha));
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
        if (m.Profile.UsesNativeProgramFiles) { await ReceiveNativeProgramAsync(m); return; }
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
    private async Task ReceiveNativeProgramAsync(MachineItem machine, FocasDirectoryEntry? entry = null)
    {
        bool fanuc = machine.Profile.Connection == ConnectionKind.FanucFocas;
        string? target = entry?.Name ?? TextPrompt.Ask("Receive CNC program", fanuc ? "Program number, for example O1001" : "Program filename in the configured iTNC folder", "", "Choose destination…");
        if (string.IsNullOrWhiteSpace(target)) return;
        var dialog = new SaveFileDialog { FileName = fanuc ? entry == null ? "fanuc-program.nc" : Path.ChangeExtension(entry.Name, ".nc") : Path.GetFileName(target), Filter = "All files|*.*" };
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
                if (entry != null && adapter is FocasProgramTransfer focas)
                    await focas.DownloadMemoryProgramAsync(entry, dialog.FileName, token);
                else await adapter.DownloadAsync(target, dialog.FileName, token);
                count = new FileInfo(dialog.FileName).Length;
                state = "DownloadComplete";
                detail = "CNC program saved locally.";
                machine.Percent = 100;
                Notification = detail;
            }
            catch (OperationCanceledException) { state = "Cancelled"; throw; }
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
        m.Detail = m.Session?.State == ConnectionState.Connected ? "Connected. Select a program to transfer." : "Select a program when ready to transfer.";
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
                machine.Status = "FTP available";
                machine.Detail = "FTP directory is reachable. FTP opens a connection for each operation.";
                machine.LastConnection = DateTime.Now.ToString("g");
                if (SelectedMachine != machine || RemoteDirectory != directory) return;
                RemoteFiles.Clear();
                SelectedRemote = null;
                foreach (var entry in files) RemoteFiles.Add(entry);
                if (showRemoteFiles) SelectedTab = 1;
            }
            catch (Exception ex)
            {
                machine.Detail = ex.Message;
                machine.Status = "FTP unavailable";
                throw;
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
        if (MessageBox.Show($"Delete {entry.FullPath} from {m.Profile.Name}?", "Confirm remote deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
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
            var p = source with { Id = Guid.NewGuid(), DncCommissioned = false }; await store.SaveAsync(p); Machines.Add(new(p));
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
        foreach (var m in Machines) { var last = records.FirstOrDefault(h => h.MachineId == m.Profile.Id && h.State is "EstimatedSerialDrainComplete" or "LocalTransmissionComplete"); if (last != null) m.LastTransfer = last.Finished.ToLocalTime().ToString("g") + " (unconfirmed)"; }
    }
    [RelayCommand] private void ToggleTheme() { var next = Theme.Current == "dark" ? "light" : "dark"; Theme.Apply(next); store.SetSetting("theme", next); }
    [RelayCommand] private void ToggleMode() => AdvancedMode = !AdvancedMode;
    [RelayCommand] private void Settings() => _ = Guard(() =>
    {
        var startup = new StartupSettings(ConnectAtLaunch, store.GetSetting(FocasLibrarySetting)) { Owner = Application.Current.MainWindow, Icon = Application.Current.MainWindow.Icon };
        if (startup.ShowDialog() == true)
        {
            ConnectAtLaunch = startup.ConnectAtLaunch;
            store.SetSetting("connect-at-launch", ConnectAtLaunch ? "true" : "false");
            store.SetSetting(FocasLibrarySetting, startup.FocasLibraryPath);
        }
        return Task.CompletedTask;
    });
    [RelayCommand] private void About() => MessageBox.Show($"OpenCNC Link {AppVersion} · MIT license\n\n" + Disclaimer.Text, "About OpenCNC Link", MessageBoxButton.OK, MessageBoxImage.Information);
    private void Tick()
    {
        if (shuttingDown) return;
        for (int i = 0; i < 200 && pendingEvents.TryDequeue(out var next); i++)
        {
            var e = next.Event; Logs.Insert(0, new(e.Time.ToLocalTime().ToString("HH:mm:ss.fff"), next.Machine.Profile.Name, e.Kind, e.Message, e.Hex ?? "", e.Ascii ?? ""));
            if (Logs.Count > 500) Logs.RemoveAt(Logs.Count - 1);
            if (e.Kind is not ("TX" or "RX")) Log.Information("Machine {MachineId} {Kind}: {Message}", next.Machine.Profile.Id, e.Kind, e.Message);
            else Log.Debug("Machine {MachineId} {Kind}: {Message}", next.Machine.Profile.Id, e.Kind, e.Message);
        }
        foreach (var m in Machines)
        {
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
            if (pendingMetrics.TryRemove(m.Profile.Id, out var metrics))
            {
                m.LatestMetrics = metrics;
                if (m.HasActiveProgram)
                {
                    m.Detail = metrics.Message;
                    m.Percent = m.ProgramLength > 0 ? metrics.BytesHandedToTransport * 100d / m.ProgramLength : 0;
                }
                if (m == SelectedMachine) ShowMetrics(metrics);
            }
        }
        if (SelectedMachine is { } selected)
        {
            var p = selected.Profile; var s = selected.Session;
            Diagnostics = $"Endpoint: {p.Endpoint}\nSocket path: {s?.LastConnectionDescription ?? "Not connected"}\nTransport state: {s?.State.ToString() ?? selected.Status}\nExpected serial settings: {p.Framing} · {p.Serial.FlowControl}\nTheoretical serial rate: {p.Serial.CharactersPerSecond:N1} bytes/s\nPaced rate: {p.Serial.CharactersPerSecond * p.Pacing.RateFraction:N1} bytes/s\nChunk / burst / estimated outstanding limit: {p.Pacing.MaxChunkBytes} / {p.Pacing.MaxBurstBytes} / {p.Pacing.MaxOutstandingBytes} B\nTCP/local bytes sent: {s?.BytesSent ?? 0:N0} · received: {s?.BytesReceived ?? 0:N0}\nLast RX: {s?.LastReceived?.ToLocalTime().ToString("G") ?? "None"}\nLast control: {(s?.Flow.LastControl is byte b ? $"0x{b:X2} at {s.Flow.LastControlAt:G}" : "None")}\nLast connection: {selected.LastConnection}\nLast disconnect: {s?.LastDisconnected?.ToLocalTime().ToString("G") ?? "None"}\nKeepalive: {p.KeepAliveSeconds}s / {p.KeepAliveIntervalSeconds}s, 3 probes\nReconnect attempts: {s?.ReconnectAttempts ?? 0}\nOwnership: {selected.Owner}\n{p.OwnershipNote}\n\nCNC acknowledgment: unavailable for raw TCP/serial.\nBuffer capacity: unknown until measured. Backlog is an estimate.\nAn idle socket cannot always be proven healthy. No heartbeat characters are sent.\nRestart safety following interruption: UNKNOWN — inspect machine and device buffers.";
        }
    }
    private void ShowMetrics(TransferMetrics m)
    {
        ByteSummary = $"{m.BytesHandedToTransport:N0} B accepted locally"; RateSummary = $"{m.BytesPerSecond:N0} B/s average";
        BacklogSummary = double.IsNaN(m.EstimatedBufferedBytes) ? "Unknown backlog" : $"{m.EstimatedBufferedBytes:N0} B estimated";
        ElapsedSummary = $"{m.Elapsed:mm\\:ss} elapsed · line {m.LinesSent:N0}";
        speeds.Enqueue(m.BytesPerSecond); while (speeds.Count > 80) speeds.Dequeue(); var scale = Math.Max(1, speeds.Max());
        GraphPoints = new PointCollection(speeds.Select((value, i) => new Point(i * 400d / 79, 54 - value / scale * 48)));
    }
    public async ValueTask DisposeAsync()
    {
        shuttingDown = true; timer.Stop(); libraryScan.Cancel(); startupStop.Cancel();
        foreach (var m in Machines) m.Cancellation?.Cancel();
        foreach (var m in Machines)
        {
            if (m.RunningOperation != null) try { await m.RunningOperation; } catch { }
            if (m.Session != null) await m.Session.DisposeAsync();
        }
        if (startupConnections != null) await startupConnections;
        startupStop.Dispose();
        libraryScan.Dispose();
    }
}

