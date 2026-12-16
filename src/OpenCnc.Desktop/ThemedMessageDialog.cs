using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OpenCnc.Desktop;

internal sealed class ThemedMessageDialog : Window
{
    internal enum CloseChoice { Cancel, Save, Discard }
    private bool discard;

    internal static CloseChoice AskToClose(Window owner, string message)
    {
        var dialog = new ThemedMessageDialog(owner, "Close OpenCNC Link?", message, warning: true,
            confirmation: true, actionLabel: "Save changes", allowDiscard: true);
        return dialog.ShowDialog() != true ? CloseChoice.Cancel : dialog.discard ? CloseChoice.Discard : CloseChoice.Save;
    }

    internal static void ShowNotice(Window? owner, string title, string message, bool warning = false) =>
        new ThemedMessageDialog(owner, title, message, warning, confirmation: false).ShowDialog();

    internal static bool Confirm(Window? owner, string title, string message, bool warning = false, string? actionLabel = null) =>
        new ThemedMessageDialog(owner, title, message, warning, confirmation: true, actionLabel).ShowDialog() == true;

    private ThemedMessageDialog(Window? owner, string title, string message, bool warning, bool confirmation, string? actionLabel = null, bool allowDiscard = false)
    {
        Title = title;
        Width = Math.Min(520, SystemParameters.WorkArea.Width - 24);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = owner is not { IsVisible: true };
        WindowStartupLocation = ShowInTaskbar ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        if (!ShowInTaskbar) Owner = owner;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        UseLayoutRounding = true;
        SetResourceReference(BackgroundProperty, "Background");
        SetResourceReference(ForegroundProperty, "Text");

        var panel = new StackPanel { Margin = new Thickness(20) };
        var body = new TextBox
        {
            Text = message,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Min(340, Math.Max(96, SystemParameters.WorkArea.Height - 160)),
            BorderThickness = new Thickness(3, 1, 1, 1),
            Padding = new Thickness(13, 10, 11, 10)
        };
        body.SetResourceReference(Control.BackgroundProperty, "Surface");
        body.SetResourceReference(Control.BorderBrushProperty, warning ? "Warning" : "Line");
        panel.Children.Add(body);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var accept = new Button
        {
            Content = confirmation ? actionLabel ?? "Yes" : "OK",
            IsDefault = !confirmation,
            MinWidth = 84,
            Margin = new Thickness(0),
            Style = (Style)FindResource("PrimaryButton")
        };
        accept.Click += (_, _) => DialogResult = true;
        Button defaultButton = accept;
        if (confirmation)
        {
            var cancel = new Button { Content = actionLabel == null ? "No" : "Cancel", IsCancel = true, IsDefault = true, MinWidth = 84 };
            actions.Children.Add(cancel);
            defaultButton = cancel;
        }
        if (allowDiscard)
        {
            var discardButton = new Button { Content = "Discard and close", MinWidth = 120 };
            discardButton.Click += (_, _) => { discard = true; DialogResult = true; };
            actions.Children.Add(discardButton);
        }
        actions.Children.Add(accept);
        panel.Children.Add(actions);
        Content = panel;
        NativeWindowFrame.ConfigureDialog(this);
        ContentRendered += (_, _) => defaultButton.Focus();
    }
}
