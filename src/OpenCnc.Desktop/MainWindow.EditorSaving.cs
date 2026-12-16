using System.IO;
using System.Windows;
using OpenCnc.Core;
using static OpenCnc.Desktop.NotepadPlusPlusEditor;

namespace OpenCnc.Desktop;

public partial class MainWindow
{
    private void RevertQuickEdits(object sender, RoutedEventArgs args)
    {
        if (vm.SelectedMachine?.Document is not { } source || !vm.SaveFileCommand.CanExecute(null)) return;
        if (ThemedMessageDialog.Confirm(this, "Revert edits?", $"Discard the unsaved transfer copy of {source.Path} and restore the text as opened?",
            warning: true, actionLabel: "Revert") && vm.SelectedMachine?.Document == source)
            vm.ProgramText = source.Text;
    }

    private async Task<string> ReadLiveEditorAsync(Session session)
    {
        if (session.Machine.Profile.Connection != session.Profile.Connection ||
            session.Machine.Profile.Program.EncodingName != session.Profile.Program.EncodingName)
            throw new InvalidOperationException("The machine profile changed. Review the draft before saving.");
        if (notepadPlusPlus.LinkedDraft(session, DraftAction.Save) != 1)
            throw new IOException($"Select the linked tab for {Path.GetFileName(session.Program.Path)} in Notepad++ and try saving again.");
        session.PendingSave = true;
        return await ReadDraftAsync(session.Path);
    }

    private async void SaveEditorFile(object sender, RoutedEventArgs args)
    {
        if (editorBridgeBusy || editorAcceptPending || embeddedSession is not { } session) return;
        await RunEditorBridgeAsync(async () =>
        {
            RefreshEmbeddedButtons();
            var source = session.Program;
            var text = await ReadLiveEditorAsync(session);
            if (TransferCopyChanged(session, text) &&
                !ThemedMessageDialog.Confirm(editorPopout ?? this, "Replace quick edits?",
                    $"Save this editor draft to {source.Path} and replace the newer quick edits?", true, "Save file")) return;
            await vm.SaveSourceAsync(session.Machine, source, text);
            notepadPlusPlus.MarkApplied(session, text);
            EditorMessage.Text = $"Saved {Path.GetFileName(source.Path)} to the PC.";
        });
    }

    private async Task<bool> ConfirmEditorCloseAsync()
    {
        if (programEditor?.Working == true) return false;
        var sessions = notepadPlusPlus.LiveSessions.ToArray();
        var dirty = sessions.Where(session => session.PendingSave || notepadPlusPlus.LinkedDraft(session, DraftAction.State) != 1).ToArray();
        var files = vm.Machines.SelectMany(machine => machine.Edits.Keys)
            .Concat(dirty.Select(session => session.Program.Path))
            .Concat(programEditor?.PendingEdits.Select(edit => edit.Source.Path) ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0 && programEditor == null && sessions.All(session => session.Parked)) return true;

        string message = files.Length == 0
            ? "The editor is open. Are you sure you want to close OpenCNC Link?"
            : "Close OpenCNC Link? Save changes writes these original PC files before closing.\n\n" + string.Join("\n", files);
        var choice = ThemedMessageDialog.AskToClose(this, message);
        if (choice == ThemedMessageDialog.CloseChoice.Cancel) return false;
        if (choice == ThemedMessageDialog.CloseChoice.Save)
        {
            IsEnabled = false;
            if (programEditor != null) programEditor.IsEnabled = false;
            if (editorPopout != null) editorPopout.IsEnabled = false;
            try { await SaveAllEditsAsync(dirty); }
            finally
            {
                IsEnabled = true;
                if (programEditor != null) programEditor.IsEnabled = true;
                if (editorPopout != null) editorPopout.IsEnabled = true;
            }
        }
        else
        {
            foreach (var session in dirty)
                notepadPlusPlus.LinkedDraft(session, DraftAction.Discard);
        }
        programEditor?.ConfirmApplicationClose();
        return true;
    }

    private async Task SaveAllEditsAsync(Session[] dirty)
    {
        // Check for conflicting copies and encoding errors before writing any of the originals.
        var changes = new Dictionary<string, (MachineItem Machine, ProgramDocument Source, string Text)>(StringComparer.OrdinalIgnoreCase);
        void Add(MachineItem machine, ProgramDocument source, string text)
        {
            if (changes.TryGetValue(source.Path, out var other) &&
                (machine != other.Machine || source.Inspection.Sha256 != other.Source.Inspection.Sha256 || !SameText(text, other.Text)))
                throw new InvalidOperationException($"There are separate edits to {source.Path}. Review and save the version you want before closing.");
            source.EncodeEdits(text);
            changes[source.Path] = (machine, source, text);
        }

        foreach (var machine in vm.Machines)
            foreach (var edit in machine.Edits.Values) Add(machine, edit.Source, edit.Text);
        if (programEditor != null)
            foreach (var edit in programEditor.PendingEdits) Add(edit.Machine, edit.Source, edit.Text);
        foreach (var session in dirty)
        {
            var text = await ReadLiveEditorAsync(session);
            var source = session.Program;
            if (TransferCopyChanged(session, text))
                throw new InvalidOperationException($"The quick editor and Notepad++ have different changes to {source.Path}. Review the two copies before closing.");
            if (changes.TryGetValue(source.Path, out var quick) && quick.Machine == session.Machine &&
                quick.Source.Inspection.Sha256 == source.Inspection.Sha256 && SameText(quick.Text, session.TransferText))
                changes.Remove(source.Path);
            Add(session.Machine, source, text);
        }
        foreach (var (machine, source, text) in changes.Values)
        {
            await vm.SaveSourceAsync(machine, source, text);
            foreach (var session in dirty.Where(s => s.Machine == machine && s.Program.Path.Equals(source.Path, StringComparison.OrdinalIgnoreCase)))
                notepadPlusPlus.MarkApplied(session, text);
        }
    }
}
