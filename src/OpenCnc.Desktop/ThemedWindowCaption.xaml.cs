using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace OpenCnc.Desktop;

public partial class ThemedWindowCaption : UserControl
{
    private readonly Window window;

    internal ThemedWindowCaption(Window window, bool canMaximize)
    {
        this.window = window;
        InitializeComponent();

        MinimizeButton.Visibility = window.ResizeMode == ResizeMode.NoResize ? Visibility.Collapsed : Visibility.Visible;
        SizeButton.Visibility = canMaximize ? Visibility.Visible : Visibility.Collapsed;
        window.StateChanged += (_, _) => UpdateSizeButton();
        UpdateSizeButton();
    }

    private void UpdateSizeButton()
    {
        bool maximized = window.WindowState == WindowState.Maximized;
        string action = maximized ? "Restore" : "Maximize";
        SizeButton.Content = maximized ? "\uE923" : "\uE922";
        SizeButton.ToolTip = action;
        AutomationProperties.SetName(SizeButton, action);
    }

    private void Minimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(window);

    private void Resize(object sender, RoutedEventArgs e)
    {
        if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
        else SystemCommands.MaximizeWindow(window);
    }

    private void Close(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(window);
}
