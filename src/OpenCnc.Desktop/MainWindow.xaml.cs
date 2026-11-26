using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Documents;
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
        if (!NativeWindowFrame.SupportsThemeColors && !SystemParameters.HighContrast) ConfigureThemedCaption();
        SourceInitialized += (_, _) => NativeWindowFrame.Apply(this, Theme.Current == "dark");
        Loaded += async (_, _) =>
        {
            await vm.InitializeAsync();
            if (!string.IsNullOrWhiteSpace(initialProgram)) try { await vm.LoadProgramAsync(initialProgram); } catch (Exception ex) { vm.Notification = ex.Message; }
        };
        Closing += OnClosing;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Preview)) RenderPreview(); };
        RenderPreview();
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
    private void RenderPreview()
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) }; var text = vm.Preview;
        int last = 0;
        foreach (Match match in Regex.Matches(text, @"\([^\r\n)]*\)|\b[GMOTN]\d+(?:\.\d+)?|%"))
        {
            paragraph.Inlines.Add(new Run(text[last..match.Index]));
            var run = new Run(match.Value);
            run.SetResourceReference(TextElement.ForegroundProperty, match.Value.StartsWith('(') ? "Muted" : "Accent");
            paragraph.Inlines.Add(run); last = match.Index + match.Length;
        }
        paragraph.Inlines.Add(new Run(text[last..])); ProgramPreview.Document = new FlowDocument(paragraph) { PagePadding = new Thickness(0) };
    }
    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            try { await vm.LoadProgramAsync(files[0]); } catch (Exception ex) { vm.Notification = ex.Message; }
    }
    private async void RemoteDoubleClick(object sender, MouseButtonEventArgs e) => await vm.OpenRemoteFolderCommand.ExecuteAsync(null);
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
