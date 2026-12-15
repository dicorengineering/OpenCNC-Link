using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

public sealed class ProfileEditor : Window
{
    public MachineProfile Profile { get; private set; }
    public string Password => password.Password;
    private readonly PasswordBox password = new();
    private readonly List<Control> fields = [];
    private readonly TabControl tabs = new();
    public ProfileEditor(MachineProfile original, string storedPassword = "")
    {
        Profile = JsonSerializer.Deserialize<MachineProfile>(JsonSerializer.Serialize(original, ProfileJson.Options), ProfileJson.Options)!;
        Title = "Machine profile · OpenCNC Link";
        Width = Math.Min(940, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(820, SystemParameters.WorkArea.Height - 24);
        MinWidth = 580;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        SetResourceReference(BackgroundProperty, "Background"); SetResourceReference(ForegroundProperty, "Text"); FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        var root = new DockPanel { Margin = new Thickness(22) }; Content = root;
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        header.Children.Add(new TextBlock { Text = "Machine profile", FontSize = 25, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock { Text = "One profile for the physical interface. Confirm settings against the actual control.", Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = "Save profile", Style = (Style)FindResource("PrimaryButton"), IsDefault = true }; var cancel = new Button { Content = "Cancel", IsCancel = true };
        buttons.Children.Add(cancel); buttons.Children.Add(save); DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons); root.Children.Add(tabs);
        var general = Page("Machine", "Choose the connection type and enter its address, serial port, or HD I/O folder.");
        Field(general, "Machine name", Profile, "Name"); Field(general, "Manufacturer", Profile, "Manufacturer"); Field(general, "Model / control", Profile, "Model"); Field(general, "Department / location", Profile, "Group");
        var connection = (ComboBox)Field(general, "Connection", Profile, "Connection").Input;
        var tcpAccess = Field(general, "TCP access", Profile, "TcpAccess");
        var host = Field(general, "Data host / IP address", Profile, "Host");
        var port = Field(general, "TCP / FTP port", Profile, "Port");
        var webHost = Field(general, "Waveshare web host (optional)", Profile, "DeviceWebHost");
        Field(general, "Default PC program folder (local / SMB)", Profile, "LibraryPath"); Field(general, "Program extensions, comma separated", Profile, "ProgramExtensions");
        Field(general, "Ownership / broker notes", Profile, "OwnershipNote");
        Field(general, "Connect on startup (direct connections)", Profile, "ConnectOnStartup");
        var localPort = Field(general, "Physical COM port", Profile, "ComPort");
        var matrixFolder = Field(general, "Mazak HD I/O folder", Profile, "MatrixIoFolder");
        PlaceFieldOver(localPort, tcpAccess);
        PlaceFieldOver(matrixFolder, host);
        matrixFolder.Input.ToolTip = @"Use the folder configured in Mazak DATA I/O, for example \\server\mazak.";
        var browseFolder = new Button { Content = "Choose folder…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) };
        Grid.SetColumn(browseFolder, Grid.GetColumn(port.Input));
        Grid.SetRow(browseFolder, Grid.GetRow(port.Input));
        general.Children.Add(browseFolder);
        browseFolder.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "Choose the Mazak HD I/O folder" };
            if (dialog.ShowDialog(this) == true && matrixFolder.Input is TextBox input)
                input.SetCurrentValue(TextBox.TextProperty, dialog.FolderName);
        };

        void UpdateConnectionFields()
        {
            bool serialConnection = connection.SelectedValue is ConnectionKind.Serial;
            bool matrix = connection.SelectedValue is ConnectionKind.MazakMatrixFolder;
            bool waveshare = connection.SelectedValue is ConnectionKind.WaveshareTcp;
            ShowField(localPort, serialConnection);
            ShowField(tcpAccess, waveshare);
            ShowField(webHost, waveshare);
            ShowField(host, !serialConnection && !matrix);
            ShowField(port, !serialConnection && !matrix);
            ShowField(matrixFolder, matrix);
            browseFolder.Visibility = matrix ? Visibility.Visible : Visibility.Collapsed;
        }
        connection.SelectionChanged += (_, _) => UpdateConnectionFields();
        UpdateConnectionFields();
        var native = Page("Native CNC", "FOCAS uses the FANUC library and program numbers in CNC memory. LSV2 transfers .H / .I programs on the iTNC.");
        Field(native, "iTNC program directory", Profile, "NativeProgramDirectory");
        var serial = Page("Serial & pacing", "4800 / 7E1 is 480 bytes/s theoretical. Defaults are tuning starting points, not measured converter capacity. Raw TCP cannot observe handshake pins.");
        Field(serial, "Baud rate", Profile.Serial, "BaudRate"); Field(serial, "Data bits", Profile.Serial, "DataBits"); Field(serial, "Parity", Profile.Serial, "Parity"); Field(serial, "Stop bits", Profile.Serial, "StopBits"); Field(serial, "Flow control", Profile.Serial, "FlowControl"); Field(serial, "DTR asserted (physical COM only)", Profile.Serial, "DtrEnable");
        Field(serial, "Maximum chunk (bytes)", Profile.Pacing, "MaxChunkBytes"); Field(serial, "Maximum burst (bytes)", Profile.Pacing, "MaxBurstBytes"); Field(serial, "Estimated outstanding allowance (bytes)", Profile.Pacing, "MaxOutstandingBytes"); Field(serial, "Rate fraction (0–1)", Profile.Pacing, "RateFraction"); Field(serial, "Character delay (ms)", Profile.Pacing, "CharacterDelayMs"); Field(serial, "Line delay (ms)", Profile.Pacing, "LineDelayMs");
        var timing = Page("Timing", "Idle connections recover automatically. Transfers never replay on reconnection. Receive-silence timeout defaults to disabled because raw CNC silence can be normal.");
        Field(timing, "Wait for initial XON", Profile.Pacing, "WaitForInitialXon"); Field(timing, "Initial delay (ms)", Profile.Pacing, "InitialDelayMs"); Field(timing, "Initial XON timeout (s)", Profile.Pacing, "InitialXonTimeoutSeconds"); Field(timing, "Pause timeout (s)", Profile.Pacing, "PauseTimeoutSeconds"); Field(timing, "Write timeout (s)", Profile.Pacing, "WriteTimeoutSeconds"); Field(timing, "Receive silence timeout (s; 0 disables)", Profile.Pacing, "ReceiveSilenceTimeoutSeconds"); Field(timing, "Estimated drain guard (ms)", Profile.Pacing, "DrainGuardMs"); Field(timing, "Connect timeout (s)", Profile, "ConnectTimeoutSeconds"); Field(timing, "TCP keepalive time (s)", Profile, "KeepAliveSeconds"); Field(timing, "TCP keepalive interval (s)", Profile, "KeepAliveIntervalSeconds"); Field(timing, "Automatic idle reconnect", Profile, "AutoReconnect"); Field(timing, "Minimum reconnect delay (ms)", Profile, "ReconnectMinMs"); Field(timing, "Maximum reconnect delay (ms)", Profile, "ReconnectMaxMs");
        var program = Page("Program", "Line endings, delimiters and prefix/suffix apply to the transfer copy. The source file remains unchanged. FANUC FOCAS handles its own upload framing.");
        var transformFields = new[]
        {
            Field(program, "Line endings", Profile.Program, "LineEnding"),
            Field(program, "Ensure % start/end delimiters", Profile.Program, "AddPercentDelimiters"),
            Field(program, "Prefix (literal text)", Profile.Program, "Prefix"),
            Field(program, "Suffix (literal text)", Profile.Program, "Suffix")
        };
        Field(program, "Text encoding for editing and transforms", Profile.Program, "EncodingName");
        void UpdateProgramFields()
        {
            bool showTransforms = connection.SelectedValue is not ConnectionKind.FanucFocas;
            foreach (var field in transformFields) ShowField(field, showTransforms);
        }
        connection.SelectionChanged += (_, _) => UpdateProgramFields();
        UpdateProgramFields();
        var ftp = Page("FTP", "FTP is available only where this exact control exposes a compatible server. Explicit FTPS validates certificates. Plain FTP is unencrypted. Passwords use current-user Windows DPAPI and are never exported.");
        Field(ftp, "Username", Profile.Ftp, "Username");
        password.Password = storedPassword;
        AddField(ftp, "Password", password);
        Field(ftp, "Remote program directory", Profile.Ftp, "RemoteDirectory"); Field(ftp, "Passive transfer mode", Profile.Ftp, "Passive"); Field(ftp, "Explicit FTPS (server support required)", Profile.Ftp, "ExplicitTls"); Field(ftp, "Timeout (s)", Profile.Ftp, "TimeoutSeconds"); Field(ftp, "Connection retries (never upload replay)", Profile.Ftp, "ConnectRetries"); Field(ftp, "Remote filename encoding", Profile.Ftp, "EncodingName"); Field(ftp, "Allowed filename regular expression", Profile.Ftp, "FilenamePattern");
        var dnc = Page("DNC validation", "DNC remains experimental. Read docs/dnc-safety.md and complete controlled no-cut commissioning. A disconnect/cancel does not stop machine motion. Any profile change requires revalidation.");
        Field(dnc, "Commissioning record (control, firmware, date, results)", Profile, "CommissioningNotes"); Field(dnc, "Enable DNC for this commissioned profile", Profile, "DncCommissioned");
        var lineStart = Field(dnc, "Allow drip-feed from a validated start line", Profile, "DncLineStartEnabled");
        lineStart.Input.ToolTip = "Enable after testing a selected-line restart with this exact control and connection.";
        save.Click += (_, _) =>
        {
            try
            {
                foreach (var field in fields)
                {
                    if (field.Visibility == Visibility.Collapsed) continue;
                    if (field is TextBox text) text.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                    if (Validation.GetHasError(field)) throw new ArgumentException("Correct the invalid field: " + field.Tag);
                }
                Profile.Validate();
                if (Profile.DncCommissioned && string.IsNullOrWhiteSpace(Profile.CommissioningNotes)) throw new ArgumentException("Record the commissioning evidence before enabling DNC.");
                if (Profile.DncLineStartEnabled && (!Profile.DncCommissioned || !Profile.UsesSerialFraming))
                    throw new ArgumentException("Enable DNC on a commissioned serial or Waveshare profile before enabling selected-line starts.");
                if (Profile.DncCommissioned && Profile != original && !ThemedMessageDialog.Confirm(this, "Commissioning acknowledgment",
                        Profile.DncLineStartEnabled
                            ? "Confirm that commissioning covers this exact setup and starting from a selected line at the control. Enable both DNC and selected-line starts for this profile?"
                            : "Confirm the recorded commissioning applies to these exact settings. Enable DNC for this profile?", warning: true)) return;
                DialogResult = true;
            }
            catch (Exception ex) { ThemedMessageDialog.ShowNotice(this, "Invalid profile", ex.Message, warning: true); }
        };
        NativeWindowFrame.ConfigureDialog(this);
    }
    private Grid Page(string title, string description)
    {
        var stack = new StackPanel { Margin = new Thickness(2, 2, 12, 0) };
        var notice = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 22) };
        notice.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        stack.Children.Add(notice);

        var panel = new Grid();
        panel.ColumnDefinitions.Add(new ColumnDefinition());
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        panel.ColumnDefinitions.Add(new ColumnDefinition());
        stack.Children.Add(panel);
        tabs.Items.Add(new TabItem
        {
            Header = title,
            Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
        });
        return panel;
    }
    private static void ShowField((TextBlock Caption, Control Input) field, bool visible)
    {
        field.Caption.Visibility = field.Input.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void PlaceFieldOver((TextBlock Caption, Control Input) field, (TextBlock Caption, Control Input) slot)
    {
        Grid.SetColumn(field.Caption, Grid.GetColumn(slot.Caption));
        Grid.SetRow(field.Caption, Grid.GetRow(slot.Caption));
        Grid.SetColumn(field.Input, Grid.GetColumn(slot.Input));
        Grid.SetRow(field.Input, Grid.GetRow(slot.Input));
    }

    private (TextBlock Caption, Control Input) Field(Grid panel, string label, object source, string property)
    {
        var type = source.GetType().GetProperty(property)!.PropertyType;
        var binding = new Binding(property) { Source = source, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnExceptions = true };
        Control control;
        if (type.IsEnum)
        {
            var combo = new ComboBox
            {
                ItemsSource = Enum.GetValues(type).Cast<Enum>().Select(value => new Choice(value, ChoiceLabel(value))).ToArray(),
                DisplayMemberPath = nameof(Choice.Label),
                SelectedValuePath = nameof(Choice.Value)
            };
            combo.SetBinding(ComboBox.SelectedValueProperty, binding);
            combo.SetBinding(ToolTipProperty, new Binding("SelectedItem.Label") { Source = combo });
            control = combo;
        }
        else if (type == typeof(bool))
        {
            var check = new CheckBox { Content = "Enabled", Margin = new Thickness(0) };
            check.SetBinding(CheckBox.IsCheckedProperty, binding);
            control = check;
        }
        else
        {
            var text = new TextBox { VerticalContentAlignment = VerticalAlignment.Center };
            text.SetBinding(TextBox.TextProperty, binding);
            control = text;
        }
        fields.Add(control);
        return (AddField(panel, label, control), control);
    }

    private static TextBlock AddField(Grid panel, string label, Control control)
    {
        // Each pair shares a label row and an input row, including when labels wrap.
        int column = panel.Children.Count % 4 == 0 ? 0 : 2;
        if (column == 0)
        {
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        int row = panel.RowDefinitions.Count - 2;
        var caption = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        Grid.SetColumn(caption, column);
        Grid.SetRow(caption, row);
        panel.Children.Add(caption);

        control.Tag = label;
        control.MinHeight = 36;
        control.Margin = new Thickness(0, 0, 0, 16);
        System.Windows.Automation.AutomationProperties.SetName(control, label);
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row + 1);
        panel.Children.Add(control);
        return caption;
    }

    private sealed record Choice(Enum Value, string Label);
    private static string ChoiceLabel(Enum value) => value switch
    {
        ConnectionKind.WaveshareTcp => "Waveshare TCP / RS232",
        ConnectionKind.Serial => "Physical COM port",
        ConnectionKind.Ftp => "FTP / FTPS",
        ConnectionKind.FanucFocas => "FANUC FOCAS2 (experimental)",
        ConnectionKind.HeidenhainLsv2 => "HEIDENHAIN LSV2 (experimental)",
        ConnectionKind.MazakMatrixFolder => "Mazatrol Matrix Nexus · HD I/O folder",
        TcpAccess.Direct => "Direct to converter",
        TcpAccess.SharedBroker => "Shared broker (exclusive access)",
        SerialFlow.XonXoff => "XON / XOFF",
        SerialFlow.RtsCts => "RTS / CTS",
        SerialFlow.DtrDsr => "DTR / DSR",
        LineEnding.CrLf => "CR + LF",
        LineEnding.Cr => "CR",
        LineEnding.Lf => "LF",
        _ => value.ToString()
    };
}
public static class TextPrompt
{
    public static string? Ask(string title, string label, string initial, string action = "Rename", string? requiredText = null, Window? owner = null)
    {
        var window = new Window
        {
            Title = title,
            Width = Math.Min(470, SystemParameters.WorkArea.Width - 24),
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner ?? Application.Current.MainWindow,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        window.SetResourceReference(Window.BackgroundProperty, "Background");
        window.SetResourceReference(Window.ForegroundProperty, "Text");
        var stack = new StackPanel { Margin = new Thickness(22) };
        stack.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        var input = new TextBox { Text = initial, Margin = new Thickness(0, 10, 0, 16) };
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        stack.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true });
        var button = new Button { Content = action, IsDefault = true, Margin = new Thickness(0) };
        bool CanConfirm() => requiredText == null || string.Equals(input.Text, requiredText, StringComparison.Ordinal);
        button.IsEnabled = CanConfirm();
        input.TextChanged += (_, _) => button.IsEnabled = CanConfirm();
        button.Click += (_, _) => { if (CanConfirm()) window.DialogResult = true; };
        buttons.Children.Add(button);
        stack.Children.Add(buttons);
        var surface = new Border { Child = stack };
        surface.SetResourceReference(Border.BackgroundProperty, "Background");
        window.Content = surface;
        window.ContentRendered += (_, _) => { input.Focus(); input.SelectAll(); };
        NativeWindowFrame.ConfigureDialog(window);
        return window.ShowDialog() == true ? input.Text : null;
    }
}
