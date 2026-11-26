using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
namespace OpenCnc.Desktop;
public partial class MainWindow : Window
{
    private readonly DashboardViewModel vm;
    private bool closing;
    public MainWindow(string? initialProgram = null)
    {
        InitializeComponent(); Width = Math.Min(Width, SystemParameters.WorkArea.Width - 30); Height = Math.Min(Height, SystemParameters.WorkArea.Height - 30); vm = new(); DataContext = vm;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/OpenCncLink.ico"));
        bool customCaption = !NativeWindowFrame.SupportsThemeColors && !SystemParameters.HighContrast;
        if (customCaption) ConfigureThemedCaption();
        SourceInitialized += (_, _) =>
        {
            if (customCaption) NativeWindowFrame.RespectMonitorWorkArea(this);
            NativeWindowFrame.Apply(this, Theme.Current == "dark");
        };
        Loaded += async (_, _) =>
        {
            await vm.InitializeAsync();
            if (!string.IsNullOrWhiteSpace(initialProgram)) try { await vm.LoadProgramAsync(initialProgram); } catch (Exception ex) { vm.Notification = ex.Message; }
        };
        Closing += OnClosing;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.ProgramPath)) { JumpLine.Text = ""; JumpMessage.Text = ""; }
        };
    }
    private void ConfigureThemedCaption()
    {
        var resize = SystemParameters.WindowResizeBorderThickness;
        const double height = 34;
        WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = Math.Max(0, height - resize.Top),
            ResizeBorderThickness = resize,
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        ThemedCaption.Height = height;
        ThemedCaption.Visibility = Visibility.Visible;
        StateChanged += (_, _) => UpdateCaptionButtons();
        UpdateCaptionButtons();
    }

    private void UpdateCaptionButtons()
    {
        bool maximized = WindowState == WindowState.Maximized;
        string action = maximized ? "Restore" : "Maximize";
        Frame.BorderThickness = maximized ? new Thickness(0) : new Thickness(1);
        CaptionSize.Content = maximized ? "\uE923" : "\uE922";
        CaptionSize.ToolTip = action;
        AutomationProperties.SetName(CaptionSize, action);
    }

    private void MinimizeCaption(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void ResizeCaption(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void CloseCaption(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);
    private void JumpToLine(object sender, RoutedEventArgs e) => MoveToLine();

    private void OnJumpLineKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        MoveToLine();
    }

    private void MoveToLine()
    {
        ProgramPreview.UpdateLayout();
        int count = ProgramPreview.LineCount;
        if (string.IsNullOrEmpty(vm.ProgramPath) || count < 1) { JumpMessage.Text = "Open a program first."; return; }
        if (!int.TryParse(JumpLine.Text, out int line) || line < 1 || line > count)
        {
            JumpMessage.Text = $"Enter a line from 1 to {count:N0}.";
            return;
        }
        JumpMessage.Text = "";
        ProgramPreview.Focus();
        ProgramPreview.Select(ProgramPreview.GetCharacterIndexFromLineIndex(line - 1), 0);
        ProgramPreview.ScrollToLine(line - 1);
    }

    private async void OnProgramKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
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

    private void OnProgramWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not TextBox editor || editor.ExtentHeight <= editor.ViewportHeight) return;
        const double pixelsPerNotch = 32;
        editor.ScrollToVerticalOffset(editor.VerticalOffset - e.Delta * pixelsPerNotch / Mouse.MouseWheelDeltaForOneLine);
        e.Handled = true;
    }
    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        e.Handled = true;
        try { await vm.LoadProgramAsync(files[0]); } catch (Exception ex) { vm.Notification = ex.Message; }
    }
    private async void RemoteDoubleClick(object sender, MouseButtonEventArgs e) => await vm.OpenRemoteFolderCommand.ExecuteAsync(null);
    private async void FocasDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement((DataGrid)sender, e.OriginalSource as DependencyObject) is DataGridRow && vm.OpenFocasEntryCommand.CanExecute(null))
            await vm.OpenFocasEntryCommand.ExecuteAsync(null);
    }
    private void OnMachineListWheel(object sender, MouseWheelEventArgs e)
    {
        if (MachineList.Template.FindName("MachineScroller", MachineList) is not ScrollViewer { ScrollableHeight: > 0 } scroller) return;

        // Scroll a fraction of the viewport rather than jumping three tall cards at a time.
        const double pixelsPerNotch = 36;
        double target = scroller.VerticalOffset - e.Delta * pixelsPerNotch / Mouse.MouseWheelDeltaForOneLine;
        scroller.ScrollToVerticalOffset(Math.Clamp(target, 0, scroller.ScrollableHeight));
        e.Handled = true;
    }
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (closing) return; e.Cancel = true;
        if (vm.Machines.Any(m => m.Busy) && MessageBox.Show("Close and cancel active operations? Buffered data cannot be recalled, and machine motion may continue.", "Close OpenCNC Link", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        IsEnabled = false; await vm.DisposeAsync(); closing = true;
        // Closing can complete synchronously when idle; schedule Close after the current Closing event unwinds.
        _ = Dispatcher.BeginInvoke(new Action(Close));
    }
}
