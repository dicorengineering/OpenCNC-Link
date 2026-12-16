using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Document;
using Microsoft.Win32;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

public partial class ProgramEditorWindow : Window
{
    private readonly MainWindow workspace;
    private readonly DashboardViewModel dashboard;
    private readonly ObservableCollection<ProgramTab> tabs = [];
    private readonly EditorBookmarkMargin bookmarkMargin = new();
    private readonly double baseFontSize;
    private ProgramTab? active;
    private bool switching;
    private bool saving;
    private bool opening;
    private bool applicationClosing;
    internal bool Working => saving || opening;
    internal IEnumerable<(MachineItem Machine, ProgramDocument Source, string Text)> PendingEdits =>
        tabs.Where(tab => tab.Dirty).Select(tab => (tab.Machine, tab.Program, tab.Document.Text));
    internal void ConfirmApplicationClose() => applicationClosing = true;
    private const string Newline = "\r\n";

    internal ProgramEditorWindow(MainWindow workspace, DashboardViewModel dashboard, EditorPalette palette, double fontSize)
    {
        this.workspace = workspace;
        this.dashboard = dashboard;
        baseFontSize = fontSize;
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
        Editor.Palette = palette;
        Editor.TextArea.LeftMargins.Insert(0, bookmarkMargin);
        bookmarkMargin.ClipToBounds = true;
        Editor.FontSize = fontSize;
        Editor.IsReadOnly = true;
        Editor.TextArea.Caret.PositionChanged += (_, _) => UpdatePosition();
        Editor.TextChanged += (_, _) =>
        {
            if (switching) return;
            HideSearchResults();
            RefreshBookmarkMargin();
            if (active is { } tab) Status.Text = tab.Dirty ? "Unsaved edits" : "";
        };
        Tabs.ItemsSource = tabs;
        NativeWindowFrame.ConfigureDialog(this);
        Loaded += (_, _) => Editor.Focus();
    }

    internal void OpenTab(MachineItem machine, MachineProfile profile, ProgramDocument program, string draft)
    {
        var tab = tabs.FirstOrDefault(candidate => candidate.Machine == machine
            && string.Equals(candidate.Path, program.Path, StringComparison.OrdinalIgnoreCase)
            && candidate.Program.Inspection.Sha256 == program.Inspection.Sha256);
        if (tab == null)
        {
            tab = new ProgramTab(machine, profile, program, draft);
            tabs.Add(tab);
        }
        Tabs.SelectedItem = tab;
        Editor.Focus();
    }

    private void SwitchTab(object sender, SelectionChangedEventArgs e)
    {
        if (active != null) active.Caret = Editor.CaretOffset;
        active = Tabs.SelectedItem as ProgramTab;
        switching = true;
        try
        {
            Editor.Document = active?.Document ?? new TextDocument();
            Editor.IsReadOnly = active?.Program.ReadOnlyReason != null || active == null;
            Editor.CaretOffset = Math.Min(active?.Caret ?? 0, Editor.Document.TextLength);
            Editor.ScrollToLine(Editor.TextArea.Caret.Line);
            SaveCopy.IsEnabled = UseDraft.IsEnabled = !Editor.IsReadOnly;
            Status.Text = active?.Program.ReadOnlyReason ?? (active == null ? "Open a program to begin." : $"Machine: {active.Machine.Profile.Name}");
            HideSearchResults();
            RefreshBookmarkMargin();
            UpdatePosition();
        }
        finally { switching = false; }
    }

    internal void UpdatePalette(EditorPalette palette)
    {
        Editor.Palette = palette;
        bookmarkMargin.InvalidateVisual();
    }

    private void UpdatePosition() => Position.Text = active == null ? "" :
        $"Line {Editor.TextArea.Caret.Line:N0}, column {Editor.TextArea.Caret.Column:N0}  ·  {Editor.Document.LineCount:N0} lines";

    private void OpenMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    private void ReturnToWorkspace(object sender, RoutedEventArgs e) => ActivateWorkspace();

    private void ActivateWorkspace()
    {
        if (workspace.WindowState == WindowState.Minimized) workspace.WindowState = WindowState.Normal;
        workspace.Activate();
    }

    private async void OpenProgram(object sender, RoutedEventArgs e) => await OpenProgramAsync();

    private async Task OpenProgramAsync()
    {
        if (opening) return;
        if (dashboard.SelectedMachine is not { } machine)
        {
            Status.Text = "Select a machine in OpenCNC Link, then open a program.";
            return;
        }
        var profile = machine.Profile;
        opening = true;
        try
        {
            if (dashboard.PickProgramFile(machine, this) is not { } path) return;
            var existing = tabs.FirstOrDefault(tab => tab.Machine == machine && string.Equals(tab.Path, path, StringComparison.OrdinalIgnoreCase));
            if (existing != null) { Tabs.SelectedItem = existing; return; }
            var program = await Task.Run(() => ProgramDocument.OpenAsync(path, profile));
            OpenTab(machine, profile, program, program.Text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            Status.Text = ex.Message;
        }
        finally { opening = false; }
    }

    private async void HandleShortcut(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.F or Key.H: ShowSearch(); break;
                case Key.O: e.Handled = true; await OpenProgramAsync(); return;
                case Key.W: CloseCurrentTab(); break;
                case Key.G: PromptForLine(); break;
                case Key.D when Editor.IsKeyboardFocusWithin: RunEditCommand("Duplicate"); break;
                case Key.L when Editor.IsKeyboardFocusWithin: RunEditCommand("Delete lines"); break;
                case Key.F2: ToggleCurrentBookmark(); break;
                case Key.Tab: CycleTabs(1); break;
                default: return;
            }
        }
        else if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            switch (e.Key)
            {
                case Key.S: e.Handled = true; await SaveCopyAsync(); return;
                case Key.Tab: CycleTabs(-1); break;
                case Key.Up when Editor.IsKeyboardFocusWithin: RunEditCommand("Move up"); break;
                case Key.Down when Editor.IsKeyboardFocusWithin: RunEditCommand("Move down"); break;
                default: return;
            }
        }
        else if (modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            bool reverse = modifiers == ModifierKeys.Shift;
            if (e.Key == Key.F3) FindMatch(reverse);
            else if (e.Key == Key.F2) JumpBookmark(reverse);
            else return;
        }
        else return;
        e.Handled = true;
    }

    private void CycleTabs(int direction)
    {
        if (tabs.Count == 0) return;
        Tabs.SelectedIndex = (Tabs.SelectedIndex + tabs.Count + direction) % tabs.Count;
        Editor.Focus();
    }

    private void CloseActiveTab(object sender, RoutedEventArgs e) => CloseCurrentTab();

    private void CloseCurrentTab()
    {
        if (active is not { } tab || saving) return;
        if (tab.Dirty && !ThemedMessageDialog.Confirm(this, "Discard edits?", $"Discard the unsaved edits in {tab.FileName}?",
                warning: true, actionLabel: "Discard edits")) return;
        int index = Tabs.SelectedIndex;
        tabs.Remove(tab);
        if (tabs.Count > 0) Tabs.SelectedIndex = Math.Min(index, tabs.Count - 1);
    }

    private void ApplyDraft(object sender, RoutedEventArgs e)
    {
        if (active is not { } tab || Editor.IsReadOnly) return;
        try
        {
            dashboard.ApplyEditorDraft(tab.Machine, tab.Profile, tab.Program, Editor.Text);
            Status.Text = $"Draft applied to {tab.Machine.Profile.Name}. The tab remains open.";
            ActivateWorkspace();
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            Status.Text = ex.Message;
        }
    }

    private async void SaveProgramCopy(object sender, RoutedEventArgs e) => await SaveCopyAsync();

    private async Task SaveCopyAsync()
    {
        if (saving || active is not { } tab || Editor.IsReadOnly) return;
        string extension = Path.GetExtension(tab.Path);
        var dialog = new SaveFileDialog
        {
            Title = "Save a new program copy", InitialDirectory = Path.GetDirectoryName(tab.Path) ?? "",
            FileName = Path.GetFileNameWithoutExtension(tab.Path) + "-edited" + extension,
            Filter = "Program files|*" + extension, DefaultExt = extension, OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName;
        if (File.Exists(path)) { Status.Text = "Choose a new filename for the copy."; return; }
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, ".opencnc-" + Guid.NewGuid().ToString("N") + ".tmp");
        string text = Editor.Text;
        saving = true;
        IsEnabled = false;
        try
        {
            await Task.Run(async () =>
            {
                try
                {
                    await tab.Program.PrepareTransferAsync(temporary, text, new ProgramOptions());
                    File.Move(temporary, path);
                }
                finally { File.Delete(temporary); }
            });
            tab.MarkSaved();
            Status.Text = $"Saved {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status.Text = ex.Message;
        }
        finally { saving = false; IsEnabled = true; }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        int unsaved = tabs.Count(tab => tab.Dirty);
        if (saving || opening || (!applicationClosing && unsaved > 0 && !ThemedMessageDialog.Confirm(this, "Discard edits?",
                $"Discard unsaved edits in {unsaved:N0} {(unsaved == 1 ? "tab" : "tabs")}?", warning: true, actionLabel: "Discard edits"))) e.Cancel = true;
        base.OnClosing(e);
    }

    private sealed class ProgramTab : INotifyPropertyChanged
    {
        public MachineItem Machine { get; }
        public MachineProfile Profile { get; }
        public ProgramDocument Program { get; }
        public TextDocument Document { get; }
        public List<TextAnchor> Bookmarks { get; } = [];
        public int Caret { get; set; }
        public string Path => Program.Path;
        public string FileName { get; }
        public bool Dirty => !Document.UndoStack.IsOriginalFile;
        public string Title => Dirty ? $"{FileName} *" : FileName;
        public event PropertyChangedEventHandler? PropertyChanged;

        public ProgramTab(MachineItem machine, MachineProfile profile, ProgramDocument program, string draft)
        {
            Machine = machine;
            Profile = profile;
            Program = program;
            FileName = System.IO.Path.GetFileName(program.Path);
            Document = new TextDocument(draft);
            Document.UndoStack.MarkAsOriginalFile();
            Document.UndoStack.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(UndoStack.IsOriginalFile)) PropertyChanged?.Invoke(this, new(nameof(Title)));
            };
        }

        public void MarkSaved() => Document.UndoStack.MarkAsOriginalFile();
    }
}
