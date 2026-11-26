using System.Windows;
using System.Windows.Controls;

namespace OpenCnc.Desktop;

internal sealed class StartupSettings : Window
{
    public bool ConnectAtLaunch { get; private set; }

    public StartupSettings(bool connectAtLaunch)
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
            Text = "Startup connections can reserve machines through the shared broker. Set exceptions in a machine profile. Program transfers and legacy COM bridges start manually.",
            TextWrapping = TextWrapping.Wrap
        };
        connectionNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(connectionNote);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var save = new Button { Content = "Save", IsDefault = true, Style = (Style)FindResource("PrimaryButton") };
        save.Click += (_, _) =>
        {
            try
            {
                var signIn = option.IsChecked == true;
                if (signIn != (registered != null)) SignInStartup.SetEnabled(signIn);
                ConnectAtLaunch = connect.IsChecked == true;
                DialogResult = true;
            }
            catch (Exception e) { MessageBox.Show(this, e.Message, "Startup setting", MessageBoxButton.OK, MessageBoxImage.Warning); }
        };
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        panel.Children.Add(actions);
        Content = panel;
    }
}
