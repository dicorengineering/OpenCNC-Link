using System.IO;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using OpenCnc.Core;
using Serilog;

namespace OpenCnc.Desktop;

public partial class DashboardViewModel
{
    private const int RecentProgramLimit = 20;
    private readonly List<LibraryEntry> programEntries = [];
    private IReadOnlyList<LibraryEntry> folderPrograms = [];
    public IReadOnlyList<LibraryEntry> Programs => programEntries;

    internal double ReadWorkspaceSize(string key, double fallback, double minimum, double maximum) =>
        double.TryParse(store.GetSetting("workspace:" + key), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? Math.Clamp(value, minimum, maximum) : fallback;

    internal void SaveWorkspaceSize(string key, double value)
    {
        try { store.SetSetting("workspace:" + key, value.ToString(CultureInfo.InvariantCulture)); }
        catch (SqliteException ex) { Log.Warning("Saving workspace size failed: {Type}", ex.GetType().Name); }
    }

    internal EditorColorSettings ReadEditorColors(string theme)
    {
        try { return EditorColorSettings.ReadStored(store.GetSetting("editor-colors:" + theme, "{}")); }
        catch (Exception ex) when (ex is JsonException or SqliteException or InvalidDataException)
        {
            Log.Warning("Reading editor colors failed: {Type}", ex.GetType().Name);
            return new();
        }
    }

    internal void SaveEditorColors(string theme, EditorColorSettings colors) =>
        store.SetSetting("editor-colors:" + theme, colors.Serialize());

    private string ProgramPickerFolder(MachineItem machine)
    {
        var configured = machine.Profile.LibraryPath?.Trim();
        if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured)) return configured;
        var last = RecentPrograms(machine).FirstOrDefault(entry => Path.IsPathFullyQualified(entry.FullPath) && machine.Profile.AllowsProgramFile(entry.FullPath));
        return last == null ? "" : Path.GetDirectoryName(last.FullPath) ?? "";
    }

    [RelayCommand]
    private Task ChooseLibraryAsync() => Guard(async () =>
    {
        var machine = RequireMachine();
        var dialog = new OpenFolderDialog
        {
            Title = "Set the default PC program folder",
            InitialDirectory = ProgramPickerFolder(machine)
        };
        if (dialog.ShowDialog() != true || !Machines.Contains(machine)) return;

        var profile = machine.Profile with { LibraryPath = dialog.FolderName };
        await RunOperationAsync(machine, async _ =>
        {
            await store.SaveAsync(profile);
            machine.Profile = profile;
        });
        if (SelectedMachine != machine) return;
        LibraryPath = machine.Profile.LibraryPath;
        await ScanLibraryAsync();
    });

    [RelayCommand]
    private Task RefreshLibraryAsync() => Guard(ScanLibraryAsync);

    private async Task ScanLibraryAsync()
    {
        libraryScan.Cancel();
        libraryScan.Dispose();
        libraryScan = new();
        var token = libraryScan.Token;
        folderPrograms = [];
        RefreshProgramList();

        var path = LibraryPath;
        if (string.IsNullOrWhiteSpace(path) || SelectedMachine is not { } machine) return;
        var extensions = machine.Profile.GetProgramExtensions().ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            var files = await Task.Run(() => ReadFolder(path, extensions, token), token);
            if (token.IsCancellationRequested) return;
            folderPrograms = files;
            RefreshProgramList();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static LibraryEntry[] ReadFolder(string path, HashSet<string> extensions, CancellationToken token)
    {
        var programs = new List<LibraryEntry>();
        foreach (var file in new DirectoryInfo(path).EnumerateFiles())
        {
            token.ThrowIfCancellationRequested();
            if (!extensions.Contains(file.Extension)) continue;
            programs.Add(new(file.Name, file.FullName, file.Length, file.LastWriteTime));
            if (programs.Count == 5000) break;
        }
        return programs.OrderBy(program => program.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private IReadOnlyList<LibraryEntry> RecentPrograms(MachineItem machine)
    {
        if (machine.RecentPrograms != null) return machine.RecentPrograms;
        try
        {
            return machine.RecentPrograms = JsonSerializer.Deserialize<LibraryEntry[]>(store.GetSetting("recent-programs:" + machine.Profile.Id, "[]")) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or SqliteException)
        {
            Log.Warning("Reading recent programs failed: {Type}", ex.GetType().Name);
            return machine.RecentPrograms = [];
        }
    }

    private void RememberProgram(MachineItem machine, ProgramDocument document)
    {
        var file = new LibraryEntry(Path.GetFileName(document.Path), document.Path, document.Inspection.Length, DateTime.Now, IsRecent: true);
        var recent = RecentPrograms(machine).Where(entry => !string.Equals(entry.FullPath, file.FullPath, StringComparison.OrdinalIgnoreCase));
        machine.RecentPrograms = recent.Prepend(file).Take(RecentProgramLimit).ToArray();
        try { store.SetSetting("recent-programs:" + machine.Profile.Id, JsonSerializer.Serialize(machine.RecentPrograms)); }
        catch (SqliteException ex) { Log.Warning("Saving recent programs failed: {Type}", ex.GetType().Name); }
        if (SelectedMachine == machine) RefreshProgramList();
    }

    private void RefreshProgramList()
    {
        programEntries.Clear();
        if (SelectedMachine is { } machine)
        {
            var recent = RecentPrograms(machine).Where(entry => machine.Profile.AllowsProgramFile(entry.FullPath)).ToArray();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, edit) in machine.Edits)
            {
                // The active file already carries its own live "Edited copy" label.
                if (string.Equals(path, machine.Document?.Path, StringComparison.OrdinalIgnoreCase)) continue;
                programEntries.Add(new(Path.GetFileName(path), path, edit.Source.Inspection.Length, default) { Edited = true });
                seen.Add(path);
            }
            programEntries.AddRange(recent.Where(entry => seen.Add(entry.FullPath)));
            programEntries.AddRange(folderPrograms.Where(entry => !seen.Contains(entry.FullPath)));
        }
        ProgramView.Refresh();
    }
}
