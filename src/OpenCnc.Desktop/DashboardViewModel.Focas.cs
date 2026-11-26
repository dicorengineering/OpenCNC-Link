using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenCnc.Core;
using OpenCnc.Infrastructure;

namespace OpenCnc.Desktop;

public partial class DashboardViewModel
{
    private const int FocasTab = 6;
    private const string FocasLibrarySetting = "focas-library";
    public ObservableCollection<FocasDirectoryEntry> FocasEntries { get; } = [];
    [ObservableProperty] private FocasDirectoryEntry? selectedFocasEntry;
    [ObservableProperty] private string focasFolder = FocasProgramTransfer.MemoryRoot;
    [ObservableProperty] private string focasPreview = "";
    [ObservableProperty] private string focasPreviewStatus = "Select a CNC program to preview it.";
    [ObservableProperty] private string focasDirectoryStatus = "Refresh to browse CNC program memory.";
    private bool focasDirectoryLoaded;

    public bool FocasBrowserVisible => SelectedMachine?.Profile.Connection == ConnectionKind.FanucFocas;

    private INativeProgramTransfer CreateNativeTransfer(MachineProfile profile)
    {
        string configured = store.GetSetting(FocasLibrarySetting);
        return NativeProgramTransfer.Create(profile, string.IsNullOrWhiteSpace(configured) ? null : configured);
    }

    private FocasProgramTransfer CreateFocasTransfer(MachineItem machine) => (FocasProgramTransfer)CreateNativeTransfer(machine.Profile);

    private void ResetFocasBrowser()
    {
        FocasFolder = FocasProgramTransfer.MemoryRoot;
        SelectedFocasEntry = null;
        FocasEntries.Clear();
        focasDirectoryLoaded = false;
        FocasDirectoryStatus = "Refresh to browse CNC program memory.";
        OnPropertyChanged(nameof(FocasBrowserVisible));
        RefreshFocasCommands();
    }

    partial void OnSelectedFocasEntryChanged(FocasDirectoryEntry? value)
    {
        FocasPreview = "";
        FocasPreviewStatus = value switch
        {
            { CanOpen: false } => "The CNC entry is protected or unavailable for preview.",
            { IsDirectory: true } => "Open the selected folder.",
            { } => "Preview or save the selected program.",
            _ => "Select a CNC program to preview it."
        };
        RefreshFocasCommands();
    }

    private bool CanRefreshFocas() => FocasBrowserVisible && SelectedMachine?.Busy == false;
    private bool CanGoUpFocas() => CanRefreshFocas() && FocasFolder != FocasProgramTransfer.MemoryRoot;
    private bool CanOpenFocas() => CanRefreshFocas() && SelectedFocasEntry?.CanOpen == true;
    private bool CanSaveFocas() => CanRefreshFocas() && SelectedFocasEntry is { CanOpen: true, IsDirectory: false };
    private bool CanSendToFocasFolder() => FocasBrowserVisible && focasDirectoryLoaded && CanSendProgram();

    private void RefreshFocasCommands()
    {
        RefreshFocasDirectoryCommand.NotifyCanExecuteChanged();
        GoUpFocasCommand.NotifyCanExecuteChanged();
        OpenFocasEntryCommand.NotifyCanExecuteChanged();
        SaveFocasProgramCommand.NotifyCanExecuteChanged();
        SendToFocasFolderCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRefreshFocas))]
    private Task RefreshFocasDirectoryAsync() => Guard(() => BrowseFocasAsync(RequireMachine(), FocasFolder));

    [RelayCommand(CanExecute = nameof(CanGoUpFocas))]
    private Task GoUpFocasAsync() => Guard(() => BrowseFocasAsync(RequireMachine(), FocasFolder[..(FocasFolder.LastIndexOf('/', FocasFolder.Length - 2) + 1)]));

    [RelayCommand(CanExecute = nameof(CanOpenFocas))]
    private Task OpenFocasEntryAsync() => Guard(async () =>
    {
        var machine = RequireMachine();
        if (SelectedFocasEntry is not { CanOpen: true } entry) return;
        if (entry.IsDirectory) { await BrowseFocasAsync(machine, entry.FullPath); return; }
        FocasPreview = "";
        FocasPreviewStatus = $"Reading {entry.Name}…";
        await RunOperationAsync(machine, async token =>
        {
            try
            {
                var result = await CreateFocasTransfer(machine).PreviewMemoryProgramAsync(entry, token);
                if (SelectedMachine != machine || SelectedFocasEntry != entry) return;
                FocasPreview = result.Text;
                FocasPreviewStatus = result.Truncated ? $"{entry.Name} · First 32 KiB" : entry.Name;
            }
            catch (Exception ex)
            {
                if (SelectedMachine == machine && SelectedFocasEntry == entry) FocasPreviewStatus = ex.Message;
                throw;
            }
        });
    });

    [RelayCommand(CanExecute = nameof(CanSaveFocas))]
    private Task SaveFocasProgramAsync() => Guard(() => ReceiveNativeProgramAsync(RequireMachine(), SelectedFocasEntry));

    [RelayCommand(CanExecute = nameof(CanSendToFocasFolder))]
    private Task SendToFocasFolderAsync() => Guard(async () =>
    {
        var machine = RequireMachine();
        string folder = FocasFolder;
        await StartSendAsync(false, folder);
        if (SelectedMachine == machine && machine.Status == "Program copied") await BrowseFocasAsync(machine, folder);
    });

    private Task BrowseFocasAsync(MachineItem machine, string folder) => RunOperationAsync(machine, async token =>
    {
        FocasDirectoryStatus = "Reading CNC memory…";
        try
        {
            var entries = await CreateFocasTransfer(machine).ListMemoryAsync(folder, token);
            if (SelectedMachine != machine) return;
            SelectedFocasEntry = null;
            FocasEntries.Clear();
            foreach (var entry in entries) FocasEntries.Add(entry);
            FocasFolder = folder;
            focasDirectoryLoaded = true;
            FocasDirectoryStatus = entries.Count == 1 ? "1 entry" : $"{entries.Count:N0} entries";
        }
        catch (Exception ex)
        {
            if (SelectedMachine == machine)
            {
                focasDirectoryLoaded = false;
                FocasDirectoryStatus = ex.Message;
            }
            throw;
        }
    });
}
