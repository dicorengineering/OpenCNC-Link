using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using OpenCnc.Core;
using OpenCnc.Infrastructure;

namespace OpenCnc.Desktop;

public partial class DashboardViewModel
{
    private const string ConfigurationFilter = "OpenCNC Link settings (*.opencnc.json)|*.opencnc.json|JSON files (*.json)|*.json";

    [RelayCommand]
    private Task ExportSettingsAsync() => Guard(async () =>
    {
        var picker = new SaveFileDialog
        {
            Title = "Export all OpenCNC Link settings",
            Filter = ConfigurationFilter, FileName = "OpenCNC-Link.opencnc.json", OverwritePrompt = true
        };
        if (picker.ShowDialog(Application.Current.MainWindow) != true) return;
        var file = ConfigurationFile.Capture(store, Machines.Select(m => m.Profile), SignInStartup.RegisteredCommand() != null);
        string text = file.Serialize();
        var temporary = Path.Combine(Path.GetDirectoryName(picker.FileName)!, $".opencnc-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, text);
            File.Move(temporary, picker.FileName, overwrite: true);
        }
        finally { File.Delete(temporary); }
        Notification = $"Exported all settings and {file.Machines.Length} machine profiles. Passwords and program files stay on this PC.";
    });

    [RelayCommand]
    private Task ImportSettingsAsync() => Guard(async () =>
    {
        if (Application.Current.MainWindow is not MainWindow owner) return;
        var picker = new OpenFileDialog
        {
            Title = "Import OpenCNC Link settings",
            Filter = "Settings and older machine profiles (*.json)|*.json", CheckFileExists = true
        };
        if (picker.ShowDialog(owner) != true) return;
        ConfigurationFile file;
        await using (var input = File.OpenRead(picker.FileName))
        {
            if (input.Length > ConfigurationFile.MaxBytes) throw new InvalidDataException("The configuration exceeds 8 MiB.");
            using var reader = new StreamReader(input);
            var json = await reader.ReadToEndAsync();
            file = await Task.Run(() => ConfigurationFile.Parse(json));
        }
        if (shuttingDown) return;
        var dialog = new ConfigurationImportDialog(owner, picker.FileName, file, Machines.Select(m => m.Profile).ToArray());
        if (dialog.ShowDialog() != true || dialog.Selection is not { } selection) return;
        if (selection.Sections.HasFlag(ConfigurationSections.Runtime) && file.Preferences?.FocasLibrary is { Length: > 0 } path)
        {
            if (!Path.IsPathFullyQualified(path) || !Path.GetFileName(path).Equals("Fwlib64.dll", StringComparison.OrdinalIgnoreCase)
                || !char.IsAsciiLetter(path[0]) || path[1] != ':' || !File.Exists(path))
                throw new InvalidOperationException("The FANUC library is unavailable on this PC. Uncheck its location and select your local Fwlib64.dll in Settings.");
            if (!ThemedMessageDialog.Confirm(owner, "Use this FANUC library?", $"Only use a trusted vendor installation on this PC.\n\n{path}", true, "Use library")) return;
        }
        owner.IsEnabled = false;
        try { await ApplyImportAsync(owner, selection); }
        finally { owner.IsEnabled = true; }
    });

    internal async Task ApplyImportAsync(MainWindow owner, ConfigurationImport import)
    {
        var sections = import.Sections;
        bool connections = sections.HasFlag(ConfigurationSections.Connections);
        var updates = new Dictionary<Guid, MachineItem>();
        foreach (var change in import.Machines.Where(c => c.Previous != null))
        {
            var previous = change.Previous!;
            var machine = Machines.FirstOrDefault(m => m.Profile.Id == previous.Id);
            if (machine == null || previous != machine.Profile)
                throw new InvalidOperationException("The machine list changed. Open the import again.");
            RequireIdle(machine);
            if (machine.ProgramLoading || machine.Bridge != null || startupConnections is { IsCompleted: false })
                throw new InvalidOperationException($"Wait for {previous.Name} to finish its current operation before importing.");
            if (connections)
            {
                RequireAcknowledged(machine);
                if (machine.Edits.Count > 0 || owner.HasEditorDraft(machine))
                    throw new InvalidOperationException($"Save or discard edits for {previous.Name} and close its editor before updating its connection.");
                var replacement = change.Profile;
                if (replacement.Connection == ConnectionKind.Ftp &&
                    (previous.Connection != ConnectionKind.Ftp || replacement.Host != previous.Host || replacement.Port != previous.Port ||
                    replacement.Ftp.Username != previous.Ftp.Username || replacement.Ftp.ExplicitTls != previous.Ftp.ExplicitTls) &&
                    credentials.Load(previous.Id).Length != 0)
                    throw new InvalidOperationException($"Clear the saved FTP password for {previous.Name} before changing its server or login.");
            }
            updates.Add(previous.Id, machine);
        }
        if (connections)
        {
            foreach (var machine in updates.Values)
            {
                machine.StartupHandled = true;
                await CloseNativeSessionAsync(machine);
                machine.IsConnected = false;
                machine.Status = machine.Profile.UsesSharedBroker ? "On-demand connection" : "Disconnected";
                machine.Owner = MachineItem.IdleOwner;
                machine.Detail = MachineItem.InitialDetail(machine.Profile);
            }
        }
        string? originalStartup = import.LaunchAtSignIn == null ? null : SignInStartup.RegisteredCommand();
        bool startupChanged = false;
        try
        {
            store.ApplyConfiguration(import, enabled =>
            {
                if (enabled == (originalStartup != null)) return;
                SignInStartup.SetEnabled(enabled);
                startupChanged = true;
            });
        }
        catch
        {
            if (startupChanged) SignInStartup.RestoreCommand(originalStartup);
            throw;
        }

        var selected = SelectedMachine;
        foreach (var change in import.Machines)
        {
            if (updates.TryGetValue(change.Profile.Id, out var existing))
            {
                if (connections)
                {
                    // Keep the row identity used by parked editor sessions. A changed connection
                    // starts with no program selected and no stale live status from the prior machine.
                    if (existing == selected) SelectedMachine = null;
                    existing.Document = null;
                    existing.DripFeed = null;
                    existing.LastSerialSession = null;
                    existing.SerialTx.Clear();
                    existing.SerialRx.Clear();
                    existing.LatestMetrics = null;
                    existing.Status = change.Profile.UsesSharedBroker ? "On-demand connection" : "Disconnected";
                    existing.Detail = MachineItem.InitialDetail(change.Profile);
                }
                existing.Profile = change.Profile;
                if (change.LegacyPort != null) existing.LegacyPort = change.LegacyPort;
            }
            else Machines.Add(new(change.Profile) { LegacyPort = change.LegacyPort ?? "", StartupHandled = true });
        }
        if (import.Machines.Count > 0)
        {
            MachineView.Refresh();
            OnPropertyChanged(nameof(MachineCount));
            SelectedMachine = selected ?? Machines.FirstOrDefault();
            if (!connections && selected != null && updates.ContainsKey(selected.Profile.Id) && sections.HasFlag(ConfigurationSections.Folders))
            {
                ResetCncBrowser();
                RemoteDirectory = selected.Profile.Ftp.RemoteDirectory;
                RemoteFiles.Clear();
                SelectedRemote = null;
                LibraryPath = selected.Profile.LibraryPath;
                _ = Guard(ScanLibraryAsync);
            }
        }
        if (sections.HasFlag(ConfigurationSections.Grouping)) GroupMachines = store.GetSetting("group") == "true";
        if (sections.HasFlag(ConfigurationSections.Mode)) AdvancedMode = store.GetSetting("view-mode") == "advanced";
        if (sections.HasFlag(ConfigurationSections.ConnectAtLaunch)) ConnectAtLaunch = store.GetSetting("connect-at-launch") == "true";
        if (sections.HasFlag(ConfigurationSections.Theme)) Theme.Apply(store.GetSetting("theme"));
        owner.RefreshConfiguration(sections);
        int added = import.Machines.Count - updates.Count;
        Notification = import.Machines.Count == 0 ? "Selected settings imported." :
            $"Settings imported. Machines added: {added}. Updated: {updates.Count}." +
            (connections ? " Check passwords and confirm DNC commissioning locally." : "");
    }
}
