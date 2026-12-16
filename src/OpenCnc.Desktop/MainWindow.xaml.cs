using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using OpenCnc.Core;
namespace OpenCnc.Desktop;
public partial class MainWindow : Window
{
    private readonly DashboardViewModel vm;
    private readonly WorkspacePaneSplit cncSplit;
    private readonly WorkspacePaneSplit programSplit;
    private bool closing;
    private bool closeReady;
    private ProgramEditorWindow? programEditor;
    private readonly NotepadPlusPlusEditor notepadPlusPlus = new();
    private bool editorBridgeBusy;
    private const double MachinePanelMinWidth = 186;
    private const double MachineDividerWidth = 12;
    private bool machinesCollapsed;
    private DoubleAnimation? machinePanelTransition;
    private double preferredMachineWidth;
    private double appliedMachineWidth = double.NaN;
    private static readonly int[] ZoomLevels = [85, 100, 115, 130, 150, 175];

    public static readonly DependencyProperty EditorFontSizeProperty = DependencyProperty.Register(nameof(EditorFontSize), typeof(double), typeof(MainWindow), new PropertyMetadata(13d));
    public static readonly DependencyProperty ShowPcFilesProperty = DependencyProperty.Register(nameof(ShowPcFiles), typeof(bool), typeof(MainWindow), new PropertyMetadata(true, OnFilesVisibilityChanged));
    public static readonly DependencyProperty ShowCncFilesProperty = DependencyProperty.Register(nameof(ShowCncFiles), typeof(bool), typeof(MainWindow), new PropertyMetadata(true, OnFilesVisibilityChanged));
    public double EditorFontSize => (double)GetValue(EditorFontSizeProperty);
    public bool ShowPcFiles { get => (bool)GetValue(ShowPcFilesProperty); set => SetValue(ShowPcFilesProperty, value); }
    public bool ShowCncFiles { get => (bool)GetValue(ShowCncFilesProperty); set => SetValue(ShowCncFilesProperty, value); }
    public MainWindow(string? initialProgram = null)
    {
        InitializeComponent(); Width = Math.Min(Width, SystemParameters.WorkArea.Width - 30); Height = Math.Min(Height, SystemParameters.WorkArea.Height - 30); vm = new(); DataContext = vm;
        preferredMachineWidth = vm.ReadWorkspaceSize("machines", 0, 0, 420);
        cncSplit = CreateSplit("cnc", CncWorkspace, CncWorkspaceSplitter, PcWorkspace, 0.52, 0.53, 350, 260, 248, 155);
        programSplit = CreateSplit("program", PcWorkspace, ProgramWorkspaceSplitter, ProgramEditorPane, 0.32, 0.38, 166, 220, 136, 146);
        cncSplit.Arrange(false, false);
        programSplit.Arrange(true, false);
        ShowPcFiles = vm.ReadWorkspaceSize("show-pc-files", 1, 0, 1) > 0;
        ShowCncFiles = vm.ReadWorkspaceSize("show-cnc-files", 1, 0, 1) > 0;
        MachineSplitter.DragCompleted += (_, e) => { if (!e.Canceled) SaveMachineWidth(); };
        MachineSplitter.AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key is Key.Left or Key.Right) Dispatcher.BeginInvoke(SaveMachineWidth, DispatcherPriority.Loaded);
        }), handledEventsToo: true);
        MachineSplitter.MouseDoubleClick += (_, e) =>
        {
            preferredMachineWidth = 0;
            appliedMachineWidth = double.NaN;
            vm.SaveWorkspaceSize("machines", 0);
            UpdateTransferLayout();
            e.Handled = true;
        };
        EditorZoom.ItemsSource = ZoomLevels.Select(percent => new ZoomChoice(percent)).ToArray();
        double savedZoom = vm.ReadWorkspaceSize("editor-zoom", 100, 85, 175);
        EditorZoom.SelectedIndex = Array.IndexOf(ZoomLevels, ZoomLevels.MinBy(level => Math.Abs(level - savedZoom)));
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/OpenCncLink.ico"));
        NativeWindowFrame.Configure(this);
        SourceInitialized += (_, _) => notepadPlusPlus.AttachToWindow(this);
        vm.ProgramSaved += notepadPlusPlus.SourceSaved;
        notepadPlusPlus.DraftChanged += ReceiveEditorDraft;
        notepadPlusPlus.AcceptFailed += EditorAcceptFailed;
        notepadPlusPlus.ColorsRequested += () => { Activate(); ShowEditorColors(); };
        ApplyEditorColors();
        Theme.Changed += OnEditorThemeChanged;
        Closed += (_, _) =>
        {
            Theme.Changed -= OnEditorThemeChanged;
            notepadPlusPlus.Dispose();
        };
        Loaded += async (_, _) =>
        {
            if (vm.ReadWorkspaceSize("machines-collapsed", 0, 0, 1) > 0) SetMachinePanelCollapsed(true);
            await vm.InitializeAsync();
            if (!string.IsNullOrWhiteSpace(initialProgram)) try { await vm.LoadProgramAsync(initialProgram); } catch (Exception ex) { vm.ShowError(ex.Message); }
        };
        Closing += OnClosing;
        vm.ProgramOpened += (_, _) =>
        {
            RefreshSavedEditorActions();
            FocusProgramEditor();
        };
        vm.ErrorRepeated += (_, _) => AnimateRepeatedError();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.ProgramPath)) { JumpLine.Text = ""; JumpMessage.Text = ""; }
            if (e.PropertyName is nameof(vm.AdvancedMode) or nameof(vm.CncBrowserVisible) or nameof(vm.SelectedTab)
                or nameof(vm.ShowingCncPreview) or nameof(vm.HasSelectedProgram)) UpdateTransferLayout();
            if (e.PropertyName is nameof(vm.ProgramPath) or nameof(vm.ProgramReadOnly) or nameof(vm.SelectedMachine)) RefreshSavedEditorActions();
        };
    }

    private void AnimateRepeatedError()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var bounce = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        foreach (var (offset, ms) in new[] { (0d, 0), (6d, 50), (-4d, 105), (2d, 160), (0d, 225) })
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(offset, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        NotificationMotion.BeginAnimation(TranslateTransform.XProperty, bounce);
    }

    private void OnLayoutSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTransferLayout();

    private WorkspacePaneSplit CreateSplit(string key, Grid grid, GridSplitter splitter, FrameworkElement second,
        double wide, double tall, double minLeft, double minRight, double minTop, double minBottom) =>
        new(grid, splitter, second, (stacked, share) => vm.SaveWorkspaceSize($"{key}-{(stacked ? "rows" : "columns")}", share),
            vm.ReadWorkspaceSize(key + "-columns", wide, 0.10, 0.85), vm.ReadWorkspaceSize(key + "-rows", tall, 0.10, 0.85),
            wide, tall, minLeft, minRight, minTop, minBottom);

    private void SaveMachineWidth()
    {
        if (machinesCollapsed || machinePanelTransition != null) return;
        preferredMachineWidth = MachineColumn.ActualWidth;
        appliedMachineWidth = preferredMachineWidth;
        vm.SaveWorkspaceSize("machines", preferredMachineWidth);
    }

    private void UpdateTransferLayout()
    {
        if (programSplit == null || DashboardLayout.ActualWidth <= 0) return;

        if (machinePanelTransition == null && !MachineSplitter.IsDragging)
        {
            var (expandedWidth, limit) = GetMachinePanelWidths();
            MachineColumn.MinWidth = machinesCollapsed ? 0 : MachinePanelMinWidth;
            MachineColumn.MaxWidth = limit;
            double width = machinesCollapsed ? 0 : expandedWidth;
            if (width != appliedMachineWidth)
            {
                appliedMachineWidth = width;
                MachineColumn.Width = new GridLength(width);
            }
        }

        if (TransferPane.ActualWidth <= 0) return;
        WorkspaceTabs.Tag = TransferPane.ActualWidth < 660 ? "Compact" : null;
        TransferStats.Columns = TransferPane.ActualWidth < 640 ? 2 : 4;
        // Keep a place for the filename even when the tools need a second row.
        double oneLineWidth = vm.ShowingCncPreview ? 640 : vm.HasSelectedProgram ? 930 : 460;
        bool wrap = ProgramToolbar.ActualWidth < oneLineWidth;
        Grid.SetColumnSpan(ProgramHeading, wrap ? 2 : 1);
        Grid.SetColumn(ProgramActions, wrap ? 0 : 1);
        // The line and zoom controls can widen the last column above View.
        // Give the left-aligned actions the full row so that column cannot clip the editor button.
        Grid.SetColumnSpan(ProgramActions, wrap ? 4 : 1);
        Grid.SetRow(ProgramActions, wrap ? 1 : 0);
        Grid.SetColumnSpan(ProgramTools, wrap ? 2 : 1);
        ProgramTools.Margin = wrap ? new Thickness(0) : new Thickness(9, 0, 6, 0);
        Grid.SetRow(ProgramViewButton, wrap ? 1 : 0);
        ProgramActions.Margin = ProgramViewButton.Margin = wrap ? new Thickness(0, 7, 0, 0) : new Thickness(0);

        bool native = vm.CncBrowserVisible && ShowCncFiles;
        bool nativeStacked = native && CncWorkspace.ActualWidth < 650;
        bool showLibrary = ShowPcFiles && !native;
        NativeProgramBrowser.Visibility = native ? Visibility.Visible : Visibility.Collapsed;
        PcLibraryPane.Visibility = showLibrary ? Visibility.Visible : Visibility.Collapsed;
        cncSplit.Arrange(native, nativeStacked);
        programSplit.Arrange(showLibrary, showLibrary && PcWorkspace.ActualWidth < 405);
        CncPaneHeading.Text = vm.SelectedMachine?.Profile.Connection == OpenCnc.Core.ConnectionKind.MazakMatrixFolder ? "HD I/O folder" : "CNC files";

        double minimum = vm.SelectedTab == DashboardViewModel.ProgramTab ? 370 : 460;
        if (vm.SelectedTab == DashboardViewModel.ProgramTab && CncWorkspace.IsVisible)
        {
            double pcHeight = programSplit.Stacked ? 304 : 170;
            double paneHeight = nativeStacked ? pcHeight + 258 : native ? Math.Max(pcHeight, 242) : pcHeight;
            double surroundingHeight = Math.Max(0, TransferPane.ActualHeight - ProgramBodyRow.ActualHeight);
            minimum = Math.Max(minimum, Math.Ceiling(surroundingHeight + paneHeight));
        }
        if (Math.Abs(TransferPane.MinHeight - minimum) > 1) TransferPane.MinHeight = minimum;
    }

    private (double Expanded, double Limit) GetMachinePanelWidths()
    {
        double availableWidth = DashboardLayout.ActualWidth - DashboardScroll.Padding.Right;
        double limit = Math.Clamp(availableWidth - 454, MachinePanelMinWidth, 384);
        double requested = preferredMachineWidth > 0 ? preferredMachineWidth : availableWidth < 1040 ? 200 : 258;
        return (Math.Clamp(requested, MachinePanelMinWidth, limit), limit);
    }

    private void FindMachine(object sender, RoutedEventArgs e)
    {
        if (machinesCollapsed) ToggleMachinePanel(sender, e);
        vm.MachineSearch = "";
        MachineSearchBox.Focus();
    }

    private void ToggleMachinePanel(object sender, RoutedEventArgs e)
    {
        SetMachinePanelCollapsed(!machinesCollapsed);
        vm.SaveWorkspaceSize("machines-collapsed", machinesCollapsed ? 1 : 0);
    }

    private void SetMachinePanelCollapsed(bool collapsed)
    {
        if (machinesCollapsed == collapsed) return;
        machinesCollapsed = collapsed;
        string action = machinesCollapsed ? "Show machine list" : "Hide machine list";
        MachinePanelButton.ToolTip = action;
        AutomationProperties.SetName(MachinePanelButton, action);

        double start = MachineColumn.ActualWidth;
        var (expandedWidth, _) = GetMachinePanelWidths();
        double target = machinesCollapsed ? 0 : expandedWidth;
        if (!SystemParameters.ClientAreaAnimation || Math.Abs(target - start) < 1)
        {
            FinishMachinePanelTransition();
            return;
        }

        var duration = TimeSpan.FromMilliseconds(220);
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var transition = new DoubleAnimation(start, target, duration) { EasingFunction = easing };
        machinePanelTransition = transition;
        transition.Completed += (_, _) =>
        {
            if (machinePanelTransition == transition) FinishMachinePanelTransition();
        };

        // Keep the list at its open width while the surrounding column clips the reveal.
        MachineWorkspace.Width = Math.Max(start, expandedWidth);
        MachineWorkspace.HorizontalAlignment = HorizontalAlignment.Left;
        MachineWorkspace.Visibility = Visibility.Visible;
        MachineWorkspace.IsHitTestVisible = false;
        KeyboardNavigation.SetTabNavigation(MachineWorkspace, KeyboardNavigationMode.None);
        MachineSplitter.Visibility = Visibility.Collapsed;
        MachineColumn.MinWidth = 0;
        MachineColumn.Width = new GridLength(Math.Max(start, target));
        MachineColumn.BeginAnimation(ColumnDefinition.MaxWidthProperty, transition);
        double dividerTarget = machinesCollapsed ? 0 : MachineDividerWidth;
        MachineDividerColumn.BeginAnimation(ColumnDefinition.MaxWidthProperty,
            new DoubleAnimation(MachineDividerColumn.ActualWidth, dividerTarget, duration) { EasingFunction = easing });
        MachineWorkspace.BeginAnimation(OpacityProperty, new DoubleAnimation(MachineWorkspace.Opacity, machinesCollapsed ? 0 : 1, duration));
    }

    private void FinishMachinePanelTransition()
    {
        machinePanelTransition = null;
        MachineWorkspace.Visibility = MachineSplitter.Visibility = machinesCollapsed ? Visibility.Collapsed : Visibility.Visible;
        MachineWorkspace.Opacity = machinesCollapsed ? 0 : 1;
        MachineWorkspace.BeginAnimation(OpacityProperty, null);
        MachineWorkspace.Width = double.NaN;
        MachineWorkspace.HorizontalAlignment = HorizontalAlignment.Stretch;
        MachineWorkspace.IsHitTestVisible = true;
        KeyboardNavigation.SetTabNavigation(MachineWorkspace, KeyboardNavigationMode.Continue);
        MachineColumn.BeginAnimation(ColumnDefinition.MaxWidthProperty, null);
        MachineDividerColumn.MaxWidth = machinesCollapsed ? 0 : MachineDividerWidth;
        MachineDividerColumn.BeginAnimation(ColumnDefinition.MaxWidthProperty, null);
        appliedMachineWidth = double.NaN;
        UpdateTransferLayout();
    }

    private static void OnFilesVisibilityChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var window = (MainWindow)sender;
        if (window.IsLoaded)
            window.vm.SaveWorkspaceSize(args.Property == ShowPcFilesProperty ? "show-pc-files" : "show-cnc-files", (bool)args.NewValue ? 1 : 0);
        window.UpdateTransferLayout();
    }

    private void ShowWorkspaceMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private void OnEditorZoomChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EditorZoom?.SelectedItem is not ZoomChoice choice) return;
        SetValue(EditorFontSizeProperty, 13 * choice.Percent / 100d);
        if (IsLoaded) vm.SaveWorkspaceSize("editor-zoom", choice.Percent);
    }

    private void OnEditorThemeChanged(object? sender, EventArgs e)
    {
        ApplyEditorColors();
        notepadPlusPlus.UpdateTheme(Theme.Current == "dark");
    }

    private void ApplyEditorColors()
    {
        string theme = Theme.Current;
        ProgramPreview.Palette = RemotePreview.Palette = ReadPalette(theme);
        programEditor?.UpdatePalette(ProgramPreview.Palette);
    }

    private void ShowEditorColors(object sender, RoutedEventArgs e) => ShowEditorColors();

    private void ShowEditorColors()
    {
        string theme = Theme.Current;
        var owner = editorPopout ?? this;
        var dialog = new EditorColorsDialog(owner, theme, vm.ReadEditorColors(theme), ReadAlternateGutter(theme));
        if (dialog.ShowDialog() != true) return;
        try
        {
            vm.SaveEditorColors(theme, dialog.Colors);
            ApplyEditorColors();
            notepadPlusPlus.UpdateColors(ReadPalette("light"), ReadPalette("dark"));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            ThemedMessageDialog.ShowNotice(owner, "Editor colors", "The colors could not be saved. " + ex.Message, warning: true);
        }
    }

    private EditorPalette ReadPalette(string theme) => new(theme == "dark", vm.ReadEditorColors(theme), ReadAlternateGutter(theme));

    private EditorTextStyle? ReadAlternateGutter(string theme) =>
        vm.ReadEditorColors(theme == "dark" ? "light" : "dark").Styles.GetValueOrDefault("Gutter");

    private sealed record ZoomChoice(int Percent)
    {
        public override string ToString() => $"{Percent}%";
    }
    private void ShowProgramEditor(object sender, RoutedEventArgs e)
    {
        vm.ShowProgramEditor();
        FocusProgramEditor();
    }

    private async void OpenProgramEditor(object sender, RoutedEventArgs e) => await OpenProgramEditorAsync(popout: false);

    private async void OpenPopoutEditor(object sender, RoutedEventArgs e) => await OpenProgramEditorAsync(popout: true);

    private async Task OpenProgramEditorAsync(bool popout)
    {
        if (editorBridgeBusy || editorAcceptPending || vm.SelectedMachine is not { ProgramLoading: false, Document: { ReadOnlyReason: null } program } machine
            || ProgramPreview.Palette is not { } palette) return;
        if (notepadPlusPlus.IsAvailable)
        {
            await RunEditorBridgeAsync(async () =>
            {
                notepadPlusPlus.UpdateColors(ReadPalette("light"), ReadPalette("dark"));
                var session = await notepadPlusPlus.OpenAsync(machine, program, vm.ProgramText);
                await ShowEditorAsync(session, popout);
            });
            return;
        }
        if (programEditor == null)
        {
            programEditor = new ProgramEditorWindow(this, vm, palette, EditorFontSize);
            programEditor.Closed += (_, _) => programEditor = null;
        }
        programEditor.OpenTab(machine, machine.Profile, program, vm.ProgramText);
        if (!programEditor.IsVisible) programEditor.Show();
        if (programEditor.WindowState == WindowState.Minimized) programEditor.WindowState = WindowState.Normal;
        programEditor.Activate();
    }

    private void RefreshSavedEditorActions()
    {
        bool hasPendingSave = vm.SelectedMachine is { Document: { ReadOnlyReason: null } program } machine
            && notepadPlusPlus.HasPendingSave(machine.Profile, program);
        SavedEditorActions.Visibility = hasPendingSave ? Visibility.Visible : Visibility.Collapsed;
        SavedEditorActions.IsEnabled = !editorBridgeBusy;
    }

    private async void UseSavedEditorDraft(object sender, RoutedEventArgs e)
    {
        if (editorBridgeBusy || vm.SelectedMachine is not { ProgramLoading: false, Document: { ReadOnlyReason: null } program } machine) return;
        var profile = machine.Profile;
        await RunEditorBridgeAsync(async () =>
        {
            if (notepadPlusPlus.FindSession(profile, program) is not { } session) return;
            string draft = await NotepadPlusPlusEditor.ReadDraftAsync(session.Path);
            if (vm.SelectedMachine != machine || machine.Document != program)
                throw new InvalidOperationException("The selection changed. Open the same machine and program to use its saved edits.");
            if (TransferCopyChanged(session, draft) && !ConfirmEditorReplacement()) return;
            vm.ApplyEditorDraft(machine, profile, program, draft);
            notepadPlusPlus.MarkApplied(session, draft);
        });
    }

    private async void ReceiveEditorDraft(NotepadPlusPlusEditor.Session session, bool accept, long revision)
    {
        if (closing) return;
        bool CanApplyInBackground() => session.Machine is { Busy: false, ProgramLoading: false, Document: { } document }
            && document.Path.Equals(session.Program.Path, StringComparison.OrdinalIgnoreCase)
            && document.Inspection.Sha256 == session.Program.Inspection.Sha256;
        try
        {
            if (revision != session.Revision || (!accept && !CanApplyInBackground())) return;
            string draft = await NotepadPlusPlusEditor.ReadDraftAsync(session.Path);
            if (closing || revision != session.Revision || (!accept && !CanApplyInBackground())) return;
            if (TransferCopyChanged(session, draft) && (!accept || !ConfirmEditorReplacement())) return;
            vm.ApplyEditorDraft(session.Machine, session.Profile, session.Program, draft, showWorkspace: accept);
            notepadPlusPlus.MarkApplied(session, draft);
            if (accept)
            {
                ParkAcceptedEditor(session);
                Activate();
                FocusProgramEditor();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            vm.ShowError(ex.Message);
            if (accept && ReferenceEquals(session, embeddedSession)) EditorMessage.Text = ex.Message;
        }
        finally
        {
            if (accept && session == embeddedSession)
            {
                editorAcceptPending = false;
                RefreshEmbeddedButtons();
            }
            RefreshSavedEditorActions();
        }
    }

    private static string ReadTransferCopy(NotepadPlusPlusEditor.Session session)
    {
        if (session.Machine.Edits.TryGetValue(session.Program.Path, out var edit) &&
            edit.Source.Inspection.Sha256 == session.Program.Inspection.Sha256) return edit.Text;
        // A quick save updates the session's source even if the operator then selects another file.
        return session.Program.Text;
    }

    private static bool TransferCopyChanged(NotepadPlusPlusEditor.Session session, string savedDraft)
    {
        string text = ReadTransferCopy(session);
        return !NotepadPlusPlusEditor.SameText(text, session.TransferText) && !NotepadPlusPlusEditor.SameText(text, savedDraft);
    }

    private bool ConfirmEditorReplacement() => ThemedMessageDialog.Confirm(editorPopout ?? this, "Replace quick edits?",
        "The transfer copy has changes made in the quick editor. Replace it with the Notepad++ draft?", warning: true);

    private async Task RunEditorBridgeAsync(Func<Task> action)
    {
        editorBridgeBusy = true;
        RefreshSavedEditorActions();
        try { await action(); }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            ThemedMessageDialog.ShowNotice(this, "Notepad++", ex.Message, warning: true);
        }
        finally
        {
            editorBridgeBusy = false;
            RefreshEmbeddedButtons();
            RefreshSavedEditorActions();
        }
    }

    private void FocusProgramEditor()
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (vm.SelectedTab != DashboardViewModel.ProgramTab || vm.ShowingCncPreview || !ProgramPreview.IsVisible) return;
            ProgramPreview.Focus();
            ProgramPreview.BringIntoView(new Rect(0, 0, 1, ProgramPreview.FontSize * 2));
        }, DispatcherPriority.Input);
    }
    private void JumpToLine(object sender, RoutedEventArgs e) => MoveToLine();

    private void OnJumpLineKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        MoveToLine();
    }

    private void MoveToLine()
    {
        int count = ProgramPreview.Document.LineCount;
        if (string.IsNullOrEmpty(vm.ProgramPath) || count < 1) { JumpMessage.Text = "Open a program first."; return; }
        if (!int.TryParse(JumpLine.Text, out int line) || line < 1 || line > count)
        {
            JumpMessage.Text = $"Enter a line from 1 to {count:N0}.";
            return;
        }
        JumpMessage.Text = "";
        ProgramPreview.Focus();
        ProgramPreview.CaretOffset = ProgramPreview.Document.GetLineByNumber(line).Offset;
        ProgramPreview.Select(ProgramPreview.CaretOffset, 0);
        ProgramPreview.ScrollToLine(line);
    }

    private async void OnProgramKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.S)
        {
            e.Handled = true;
            if (vm.SaveFileCommand.CanExecute(null)) await vm.SaveFileCommand.ExecuteAsync(null);
        }
        if (e.Key == Key.G)
        {
            JumpLine.Focus();
            JumpLine.SelectAll();
            e.Handled = true;
        }
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (vm.SendCommand.CanExecute(null)) await vm.SendCommand.ExecuteAsync(null);
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        e.Handled = true;
        try { await vm.LoadProgramAsync(files[0]); } catch (Exception ex) { vm.ShowError(ex.Message); }
    }
    private async void RemoteDoubleClick(object sender, MouseButtonEventArgs e) => await vm.OpenRemoteFolderCommand.ExecuteAsync(null);
    private async void CncEntryDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement((DataGrid)sender, e.OriginalSource as DependencyObject) is DataGridRow && vm.OpenCncEntryCommand.CanExecute(null))
            await vm.OpenCncEntryCommand.ExecuteAsync(null);
    }
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (closeReady) return;
        e.Cancel = true;
        if (closing || editorBridgeBusy) return;
        if (editorAcceptPending || vm.Machines.Any(m => m.SavingProgram != null)) return;
        closing = true;
        if (vm.Machines.Any(m => m.Busy) && !ThemedMessageDialog.Confirm(this, "Close OpenCNC Link",
                "Close and cancel active operations? Buffered data cannot be recalled, and machine motion may continue.", warning: true))
        {
            closing = false;
            return;
        }
        try
        {
            if (!await ConfirmEditorCloseAsync()) { closing = false; return; }
        }
        catch (Exception ex)
        {
            closing = false;
            ThemedMessageDialog.ShowNotice(this, "OpenCNC Link is still open", ex.Message, warning: true);
            return;
        }
        programEditor?.Close();
        if (programEditor != null)
        {
            closing = false;
            return;
        }
        LeaveEmbeddedEditor();
        IsEnabled = false;
        await vm.DisposeAsync();
        closeReady = true;
        // Closing can complete synchronously when idle; schedule Close after the current Closing event unwinds.
        _ = Dispatcher.BeginInvoke(new Action(Close));
    }
}
