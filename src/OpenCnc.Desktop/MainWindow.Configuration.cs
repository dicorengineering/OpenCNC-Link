using OpenCnc.Infrastructure;

namespace OpenCnc.Desktop;

public partial class MainWindow
{
    internal bool HasEditorDraft(MachineItem machine) =>
        programEditor?.PendingEdits.Any(e => e.Machine == machine) == true ||
        notepadPlusPlus.LiveSessions.Any(s => s.Machine == machine && (!s.Parked || s.PendingSave ||
            notepadPlusPlus.LinkedDraft(s, NotepadPlusPlusEditor.DraftAction.State) != 1));

    internal void RefreshConfiguration(ConfigurationSections sections)
    {
        if (sections.HasFlag(ConfigurationSections.Layout))
        {
            preferredMachineWidth = vm.ReadWorkspaceSize("machines", 0, 0, 420);
            appliedMachineWidth = double.NaN;
            cncSplit.Restore(vm.ReadWorkspaceSize("cnc-columns", .52, .1, .85), vm.ReadWorkspaceSize("cnc-rows", .53, .1, .85));
            programSplit.Restore(vm.ReadWorkspaceSize("program-columns", .32, .1, .85), vm.ReadWorkspaceSize("program-rows", .38, .1, .85));
            ShowPcFiles = vm.ReadWorkspaceSize("show-pc-files", 1, 0, 1) > 0;
            ShowCncFiles = vm.ReadWorkspaceSize("show-cnc-files", 1, 0, 1) > 0;
            double zoom = vm.ReadWorkspaceSize("editor-zoom", 100, 85, 175);
            EditorZoom.SelectedIndex = Array.IndexOf(ZoomLevels, ZoomLevels.MinBy(level => Math.Abs(level - zoom)));
            SetMachinePanelCollapsed(vm.ReadWorkspaceSize("machines-collapsed", 0, 0, 1) > 0);
            UpdateTransferLayout();
        }
        if ((sections & (ConfigurationSections.LightColors | ConfigurationSections.DarkColors)) != 0)
        {
            ApplyEditorColors();
            notepadPlusPlus.UpdateColors(ReadPalette("light"), ReadPalette("dark"));
        }
        RefreshSavedEditorActions();
    }
}
