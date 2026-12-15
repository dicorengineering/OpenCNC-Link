using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OpenCnc.Infrastructure;

namespace OpenCnc.Desktop;

internal sealed class StartupSettings : Window
{
    public bool ConnectAtLaunch { get; private set; }
    public string FocasLibraryPath { get; private set; } = "";

    public StartupSettings(bool connectAtLaunch, string focasLibraryPath)
    {
        Title = "Settings · OpenCNC Link";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Background");
        SetResourceReference(ForegroundProperty, "Text");

        var panel = new StackPanel { Margin = new Thickness(24) };
        var registered = SignInStartup.RegisteredCommand();
        panel.Children.Add(new TextBlock { Text = "Windows startup", FontSize = 23, FontWeight = FontWeights.SemiBold });
        var option = new CheckBox { Content = "Launch OpenCNC Link when I sign in", IsChecked = registered != null };
        panel.Children.Add(option);
        var note = new TextBlock
        {
            Text = "Starts the app after you sign in to this Windows account.",
            TextWrapping = TextWrapping.Wrap
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(note);
        var connect = new CheckBox { Content = "Connect to saved machines when the app opens", IsChecked = connectAtLaunch, Margin = new Thickness(0, 18, 0, 8) };
        panel.Children.Add(connect);
        var connectionNote = new TextBlock
        {
            Text = "Shared broker profiles reserve access when sending. Set exceptions for startup connections in each machine profile.",
            TextWrapping = TextWrapping.Wrap
        };
        connectionNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(connectionNote);

        var runtime = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (string.Equals(focasLibraryPath, NativeProgramTransfer.InstalledFocasRuntime, StringComparison.OrdinalIgnoreCase))
            focasLibraryPath = "";
        var library = new TextBox { Text = focasLibraryPath, Margin = new Thickness(0, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(library, "Path to Fwlib64.dll");
        var browse = new Button { Content = "Browse…", Margin = new Thickness(0) };
        browse.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = "Select the FANUC Windows x64 library", Filter = "FANUC x64 runtime|Fwlib64.dll" };
            if (dialog.ShowDialog(this) == true) library.Text = dialog.FileName;
        };
        DockPanel.SetDock(browse, Dock.Right);
        runtime.Children.Add(browse);
        runtime.Children.Add(library);
        var vendor = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        vendor.Children.Add(runtime);
        var runtimeNote = new TextBlock { Text = "Choose Fwlib64.dll from your vendor package. Leave this blank to let OpenCNC Link find the installed runtime.", TextWrapping = TextWrapping.Wrap };
        runtimeNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        vendor.Children.Add(runtimeNote);
        var fanucStatus = new TextBlock
        {
            Text = NativeProgramTransfer.FindFocasRuntime(focasLibraryPath) == null
                ? "FANUC support can be added through OpenCNC Link Setup."
                : "FANUC FOCAS2 runtime available.",
            Margin = new Thickness(0, 16, 0, 5), TextWrapping = TextWrapping.Wrap
        };
        panel.Children.Add(fanucStatus);
        panel.Children.Add(new Expander { Header = "Custom FANUC runtime", Content = vendor });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var save = new Button { Content = "Save", IsDefault = true, Style = (Style)FindResource("PrimaryButton") };
        save.Click += (_, _) =>
        {
            try
            {
                string path = library.Text.Trim().Trim('"');
                if (path.Length > 0 && (!Path.IsPathFullyQualified(path) || !Path.GetFileName(path).Equals("Fwlib64.dll", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)))
                    throw new ArgumentException("Choose the full path to the installed FANUC Fwlib64.dll.");
                var signIn = option.IsChecked == true;
                if (signIn != (registered != null)) SignInStartup.SetEnabled(signIn);
                ConnectAtLaunch = connect.IsChecked == true;
                FocasLibraryPath = path;
                DialogResult = true;
            }
            catch (Exception e) { ThemedMessageDialog.ShowNotice(this, "OpenCNC Link settings", e.Message, warning: true); }
        };
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        panel.Children.Add(actions);
        Content = panel;
        NativeWindowFrame.ConfigureDialog(this);
    }
}
