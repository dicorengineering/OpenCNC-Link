using System.IO;
using CommunityToolkit.Mvvm.Input;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

public partial class DashboardViewModel
{
    internal event Action<MachineItem, ProgramDocument, ProgramDocument>? ProgramSaved;

    private bool CanSaveFile() => ProgramHasEdits && SelectedTab == ProgramTab && ShowingPcProgram &&
        SelectedMachine is { Busy: false, ProgramLoading: false, Document.ReadOnlyReason: null };

    [RelayCommand(CanExecute = nameof(CanSaveFile))]
    private Task SaveFileAsync() => Guard(async () =>
    {
        if (!CanSaveFile() || SelectedMachine is not { Document: { } document } machine) return;
        await SaveSourceAsync(machine, document, ProgramText);
        if (SelectedMachine == machine) Notification = $"Saved {Path.GetFileName(document.Path)} to the PC.";
    });

    internal async Task SaveSourceAsync(MachineItem machine, ProgramDocument source, string text)
    {
        RequireIdle(machine);
        if (machine.ProgramLoading || !Machines.Contains(machine))
            throw new InvalidOperationException("Wait for the program to finish loading and check its machine profile.");
        var profile = machine.Profile;
        var initialText = machine.DraftText;
        RequireProgramType(profile, source.Path);
        bool active = machine.Document?.Path.Equals(source.Path, StringComparison.OrdinalIgnoreCase) == true;
        if ((active && machine.Document!.Inspection.Sha256 != source.Inspection.Sha256) ||
            (machine.Edits.TryGetValue(source.Path, out var edit) && edit.Source.Inspection.Sha256 != source.Inspection.Sha256))
            throw new IOException("A different revision is already open. Review the PC file before saving.");

        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        machine.SavingProgram = completed.Task;
        machine.ProgramLoading = true;
        if (SelectedMachine == machine) RefreshSendCommands();
        try
        {
            var saved = await Task.Run(() => source.SaveEditsAsync(text, profile));
            // Keep keystrokes made while a slow network share was writing.
            var latest = machine.DraftText;
            machine.Edits.Remove(source.Path);
            if (active)
            {
                machine.Document = saved;
                if (latest != null && latest != initialText) machine.DraftText = latest;
                if (SelectedMachine == machine) RefreshProgramEditor();
            }
            RememberProgram(machine, saved);
            ProgramSaved?.Invoke(machine, source, saved);
        }
        finally
        {
            machine.ProgramLoading = false;
            machine.SavingProgram = null;
            completed.SetResult();
            if (SelectedMachine == machine) RefreshSendCommands();
        }
    }
}
