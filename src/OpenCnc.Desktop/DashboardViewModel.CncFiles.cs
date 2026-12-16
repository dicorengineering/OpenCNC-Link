using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenCnc.Core;
using OpenCnc.Infrastructure;

namespace OpenCnc.Desktop;

public partial class DashboardViewModel
{
    private const string FocasLibrarySetting = "focas-library";
    public ObservableCollection<CncDirectoryEntry> CncEntries { get; } = [];
    [ObservableProperty] private CncDirectoryEntry? selectedCncEntry;
    [ObservableProperty] private string cncFolder = "";
    [ObservableProperty] private string cncPreview = "";
    [ObservableProperty] private string cncPreviewStatus = "Select a CNC program to preview it.";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowingPcProgram))] [NotifyCanExecuteChangedFor(nameof(SaveFileCommand))] private bool showingCncPreview;
    [ObservableProperty] private string cncDirectoryStatus = "Connect or refresh to browse CNC files.";
    private string? cncParentFolder;
    private bool cncFolderListed;
    private string? listedFtpFolder;

    public bool CncBrowserVisible => SelectedMachine?.Profile.UsesProgramDirectory == true;
    public bool CncFolderActionsVisible => SelectedMachine?.Profile.UsesNativeProgramFiles == true;
    public bool ShowingPcProgram => !ShowingCncPreview;
    public bool FtpFolderDefaultVisible => SelectedMachine?.Profile.Connection == ConnectionKind.Ftp;
    public string CncFolderDefaultAction => IsCncFolderDefault ? "Clear default" : "Make default";
    public string CncFolderDefaultHint => SelectedMachine?.Profile.DefaultCncFolder is { Length: > 0 } folder
        ? $"Default destination: {folder}" : "Use this folder when opening this machine and when sending a program.";
    private bool IsCncFolderDefault => CncFolder.Length != 0 && CncFolder == SelectedMachine?.Profile.DefaultCncFolder;
    private string ProgramDirectoryLabel => SelectedMachine?.Profile.Connection == ConnectionKind.MazakMatrixFolder ? "HD I/O folder" : "CNC directory";

    internal void ShowProgramEditor()
    {
        ShowingCncPreview = false;
        SelectedTab = ProgramTab;
    }

    private INativeProgramTransfer CreateNativeTransfer(MachineProfile profile)
    {
        string configured = store.GetSetting(FocasLibrarySetting);
        return NativeProgramTransfer.Create(profile, string.IsNullOrWhiteSpace(configured) ? null : configured);
    }

    private INativeProgramBrowser CreateCncBrowser(MachineItem machine) => (INativeProgramBrowser)CreateNativeTransfer(machine.Profile);

    private void ResetCncBrowser()
    {
        CncFolder = CncBrowserVisible && SelectedMachine is { } machine ? PreferredCncFolder(machine) : "";
        ShowingCncPreview = false;
        SelectedCncEntry = null;
        CncEntries.Clear();
        cncParentFolder = null;
        cncFolderListed = false;
        listedFtpFolder = null;
        CncDirectoryStatus = $"Connect or refresh to browse the {ProgramDirectoryLabel}.";
        OnPropertyChanged(nameof(CncBrowserVisible));
        OnPropertyChanged(nameof(CncFolderActionsVisible));
        OnPropertyChanged(nameof(FtpFolderDefaultVisible));
        RefreshCncCommands();
    }

    private string PreferredCncFolder(MachineItem machine) => string.IsNullOrWhiteSpace(machine.Profile.DefaultCncFolder)
        ? CreateCncBrowser(machine).InitialFolder : machine.Profile.DefaultCncFolder;

    private bool CanSetCncFolderDefault() => CanRefreshCnc() && (cncFolderListed || IsCncFolderDefault);
    private bool CanSetFtpFolderDefault() => SelectedMachine is { Busy: false, Profile.Connection: ConnectionKind.Ftp } machine
        && listedFtpFolder == RemoteDirectory && machine.Profile.Ftp.RemoteDirectory != RemoteDirectory;

    [RelayCommand(CanExecute = nameof(CanSetCncFolderDefault))]
    private Task SetCncFolderDefaultAsync() => Guard(async () =>
    {
        var machine = RequireMachine();
        if (!CanSetCncFolderDefault()) return;
        var folder = IsCncFolderDefault ? "" : CncFolder;
        await SaveFolderDefaultAsync(machine, machine.Profile with { DefaultCncFolder = folder });
        if (SelectedMachine == machine && folder.Length == 0 && !cncFolderListed) ResetCncBrowser();
    });

    [RelayCommand(CanExecute = nameof(CanSetFtpFolderDefault))]
    private Task SetFtpFolderDefaultAsync() => Guard(async () =>
    {
        var machine = RequireMachine();
        if (!CanSetFtpFolderDefault()) return;
        await SaveFolderDefaultAsync(machine, machine.Profile with { Ftp = machine.Profile.Ftp with { RemoteDirectory = RemoteDirectory } });
    });

    private Task SaveFolderDefaultAsync(MachineItem machine, MachineProfile profile) => RunOperationAsync(machine, async _ =>
    {
        await store.SaveAsync(profile);
        machine.Profile = profile;
        Notification = $"{profile.Name}: Default destination updated.";
    });

    partial void OnRemoteDirectoryChanged(string value) => SetFtpFolderDefaultCommand.NotifyCanExecuteChanged();

    partial void OnSelectedCncEntryChanged(CncDirectoryEntry? value)
    {
        ShowingCncPreview = false;
        CncPreview = "";
        CncPreviewStatus = value switch
        {
            { CanOpen: false } => "The CNC entry is protected or unavailable for preview.",
            { IsDirectory: true } => "Open the selected folder.",
            { } => "Preview or save the selected program.",
            _ => "Select a CNC program to preview it."
        };
        RefreshCncCommands();
    }

    private bool CanRefreshCnc() => CncBrowserVisible && SelectedMachine?.Busy == false;
    private bool CanGoUpCnc() => CanRefreshCnc() && cncParentFolder != null;
    private bool CanOpenCnc() => CanRefreshCnc() && SelectedCncEntry?.CanOpen == true;
    private bool CanSaveCnc() => CanRefreshCnc() && SelectedCncEntry is { CanOpen: true, IsDirectory: false };
    private bool CanCreateCncFolder() => CncFolderActionsVisible && CanRefreshCnc() && cncFolderListed
        && (SelectedMachine?.Profile.Connection != ConnectionKind.FanucFocas || FocasProgramTransfer.IsUserProgramFolder(CncFolder));
    private bool CanDeleteCncEntry() => CncFolderActionsVisible && CanRefreshCnc() && cncFolderListed && SelectedCncEntry?.CanDelete == true;

    private void RefreshCncCommands()
    {
        RefreshCncDirectoryCommand.NotifyCanExecuteChanged();
        GoUpCncCommand.NotifyCanExecuteChanged();
        OpenCncEntryCommand.NotifyCanExecuteChanged();
        SaveCncProgramCommand.NotifyCanExecuteChanged();
        CreateCncFolderCommand.NotifyCanExecuteChanged();
        DeleteCncEntryCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CncFolderDefaultAction));
        OnPropertyChanged(nameof(CncFolderDefaultHint));
        SetCncFolderDefaultCommand.NotifyCanExecuteChanged();
        SetFtpFolderDefaultCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRefreshCnc))]
    private Task RefreshCncDirectoryAsync() => Guard(() => BrowseCncAsync(RequireMachine(), CncFolder));

    [RelayCommand(CanExecute = nameof(CanGoUpCnc))]
    private Task GoUpCncAsync() => cncParentFolder is { } folder ? Guard(() => BrowseCncAsync(RequireMachine(), folder)) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanOpenCnc))]
    private Task OpenCncEntryAsync() => Guard(async () =>
    {
        var machine = RequireMachine();
        if (SelectedCncEntry is not { CanOpen: true } entry) return;
        if (entry.IsDirectory) { await BrowseCncAsync(machine, entry.FullPath); return; }
        ShowingCncPreview = true;
        CncPreview = "";
        CncPreviewStatus = $"Reading {entry.Name}…";
        await RunOperationAsync(machine, async token =>
        {
            try
            {
                var result = await CreateCncBrowser(machine).PreviewAsync(entry, token);
                if (SelectedMachine != machine || SelectedCncEntry != entry) return;
                CncPreview = result.Text;
                CncPreviewStatus = result.Truncated ? $"{entry.Name} · Read-only · First 32 KiB" : $"{entry.Name} · Read-only";
            }
            catch (Exception ex)
            {
                if (SelectedMachine == machine && SelectedCncEntry == entry) CncPreviewStatus = ex.Message;
                throw;
            }
        });
    });

    [RelayCommand(CanExecute = nameof(CanSaveCnc))]
    private Task SaveCncProgramAsync() => Guard(() => ReceiveNativeProgramAsync(RequireMachine(), SelectedCncEntry));

    [RelayCommand(CanExecute = nameof(CanCreateCncFolder))]
    private Task CreateCncFolderAsync() => Guard(async () =>
    {
        if (!CanCreateCncFolder()) return;
        var machine = RequireMachine();
        var profile = machine.Profile;
        string folder = CncFolder;
        string? name = TextPrompt.Ask("New CNC folder", $"Name for a new folder on {profile.Name}\n\n{folder}", "", "Create folder");
        if (name == null) return;
        if (SelectedMachine != machine || machine.Profile != profile || CncFolder != folder || !CanCreateCncFolder())
            throw new InvalidOperationException("The selection changed. Open the destination folder again.");

        machine.StartupHandled = true;
        string created = "";
        await RunOperationAsync(machine, async token =>
        {
            var editor = (INativeProgramDirectoryEditor)CreateNativeTransfer(profile);
            created = await editor.CreateFolderAsync(folder, name.Trim(), token);
            machine.Detail = $"Created {created}.";
            Notification = $"{profile.Name}: {machine.Detail}";
        });
        if (!shuttingDown && SelectedMachine == machine && CncFolder == folder)
        {
            await BrowseCncAsync(machine, folder);
            if (SelectedMachine == machine && CncFolder == folder)
                SelectedCncEntry = CncEntries.FirstOrDefault(entry => entry.FullPath == created);
        }
    });

    [RelayCommand(CanExecute = nameof(CanDeleteCncEntry))]
    private Task DeleteCncEntryAsync() => Guard(async () =>
    {
        if (!CanDeleteCncEntry() || SelectedCncEntry is not { } entry) return;
        var machine = RequireMachine();
        var profile = machine.Profile;
        string folder = CncFolder;
        string kind = entry.IsDirectory ? "folder" : "program";
        string prompt = $"Permanently delete {entry.Name} from {profile.Name}?\n\n{entry.FullPath}\n\n";
        if (entry.IsDirectory) prompt += "The folder must be empty.\n";
        if (TextPrompt.Ask($"Delete CNC {kind}", prompt + "Type DELETE to confirm.", "", $"Delete {kind}", requiredText: "DELETE") == null) return;
        if (SelectedMachine != machine || machine.Profile != profile || CncFolder != folder || SelectedCncEntry != entry || !CanDeleteCncEntry())
            throw new InvalidOperationException("The selection changed. Select the CNC entry again.");

        machine.StartupHandled = true;
        await RunOperationAsync(machine, async token =>
        {
            var editor = (INativeProgramDirectoryEditor)CreateNativeTransfer(profile);
            try { await editor.DeleteEntryAsync(entry, token); }
            catch (Exception ex) { machine.Detail = ex.Message; throw; }
            machine.Detail = $"Deleted {entry.FullPath}.";
            Notification = $"{profile.Name}: {machine.Detail}";
            if (SelectedMachine == machine && CncFolder == folder && cncFolderListed)
            {
                if (SelectedCncEntry == entry) SelectedCncEntry = null;
                CncEntries.Remove(entry);
                ShowCncEntryCount();
            }
            if (entry.IsDirectory) await MoveDeletedFolderDefaultsAsync(machine, entry.FullPath, folder);
        });
    });

    private async Task MoveDeletedFolderDefaultsAsync(MachineItem machine, string deletedPath, string parent)
    {
        var profile = machine.Profile;
        string? Normalize(string? path) => (profile.Connection == ConnectionKind.HeidenhainLsv2 ? path?.Replace('/', '\\') : path)?.TrimEnd('/', '\\');
        bool WasDeleted(string? path) => string.Equals(Normalize(path), Normalize(deletedPath), StringComparison.OrdinalIgnoreCase);
        bool moveDefault = WasDeleted(profile.DefaultCncFolder);
        bool moveInitial = profile.Connection == ConnectionKind.HeidenhainLsv2 && WasDeleted(profile.NativeProgramDirectory);
        if (!moveDefault && !moveInitial) return;
        var updated = profile with
        {
            DefaultCncFolder = moveDefault ? parent : profile.DefaultCncFolder,
            NativeProgramDirectory = moveInitial ? parent : profile.NativeProgramDirectory
        };
        machine.Profile = updated;
        try { await store.SaveAsync(updated); }
        catch (Microsoft.Data.Sqlite.SqliteException ex) { throw new InvalidOperationException("The folder was deleted. The saved path could not be updated.", ex); }
        Notification = $"{profile.Name}: Folder deleted. The saved path now points to {parent}.";
    }

    private Task BrowseCncAsync(MachineItem machine, string folder, CancellationToken cancellation = default) => RunOperationAsync(machine, async token =>
    {
        if (SelectedMachine == machine) CncDirectoryStatus = $"Reading {ProgramDirectoryLabel}…";
        try
        {
            var browser = CreateCncBrowser(machine);
            var entries = await browser.ListDirectoryAsync(folder, token);
            machine.IsConnected = true;
            if (SelectedMachine != machine) return;
            SelectedCncEntry = null;
            CncEntries.Clear();
            foreach (var entry in entries) CncEntries.Add(entry);
            CncFolder = folder;
            cncParentFolder = browser.ParentFolder(folder);
            cncFolderListed = true;
            ShowCncEntryCount();
        }
        catch (Exception ex)
        {
            if (SelectedMachine == machine) CncDirectoryStatus = ex.Message;
            throw;
        }
    }, cancellation);

    private void ShowCncEntryCount() => CncDirectoryStatus = CncEntries.Count switch
    {
        0 => "This folder is empty.",
        1 => "1 entry",
        int count => $"{count:N0} entries"
    };
}
