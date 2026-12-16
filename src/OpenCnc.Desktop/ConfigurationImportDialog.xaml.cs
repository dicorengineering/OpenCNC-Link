using System.IO;
using System.Windows;
using System.Windows.Controls;
using OpenCnc.Core;
using OpenCnc.Infrastructure;
using static OpenCnc.Infrastructure.ConfigurationSections;

namespace OpenCnc.Desktop;

public partial class ConfigurationImportDialog : Window
{
    private readonly ConfigurationFile file;
    private readonly IReadOnlyList<MachineProfile> local;
    private readonly Dictionary<ConfigurationSections, CheckBox> options = [];
    private readonly List<(CheckBox Check, ConfigurationMachine Source, MachineProfile? Local)> rows = [];
    internal ConfigurationImport? Selection { get; private set; }

    internal ConfigurationImportDialog(Window owner, string path, ConfigurationFile source, IReadOnlyList<MachineProfile> profiles)
    {
        InitializeComponent();
        Owner = owner;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 32);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 32);
        file = source;
        local = profiles;
        SourceLabel.Text = (file.ProfilesOnly ? "Legacy profiles  ·  " : "") + Path.GetFileName(path);
        SourceLabel.ToolTip = path;
        MachineHeading.Text = $"Machines ({file.Machines.Length})";
        if (file.Machines.Length == 0) MachineBox.Visibility = Visibility.Collapsed;
        if (file.ProfilesOnly)
        {
            PreferencesBox.Visibility = Passthrough.Visibility = Visibility.Collapsed;
            Height = Math.Min(Height, 490);
        }
        foreach (var machine in file.Machines) AddMachine(machine);
        if (file.Preferences is { } prefs)
        {
            AddOption(AppearanceChoices, ConfigurationSections.Theme, $"Theme · {prefs.Theme}");
            AddOption(AppearanceChoices, Mode, prefs.AdvancedMode ? "Advanced mode" : "Basic mode");
            AddOption(AppearanceChoices, Grouping, prefs.GroupMachines ? "Group machines" : "Ungroup machines");
            AddOption(AppearanceChoices, Layout, $"Panels and zoom · {file.Layout!["editor-zoom"]}%");
            AddOption(AppearanceChoices, LightColors, "Light editor colors");
            AddOption(AppearanceChoices, DarkColors, "Dark editor colors");
            AddOption(StartupChoices, ConnectAtLaunch, prefs.ConnectAtLaunch ? "Connect on launch · on" : "Connect on launch · off");
            AddOption(StartupChoices, SignIn, prefs.LaunchAtSignIn ? "Launch at Windows sign-in · on" : "Launch at Windows sign-in · off", false);
            AddOption(StartupChoices, Runtime, "FANUC runtime location", false);
            RuntimePath.Text = string.IsNullOrWhiteSpace(prefs.FocasLibrary) ? "Find the installed runtime automatically" : prefs.FocasLibrary;
        }
        Connections.Click += Refresh;
        Folders.Click += Refresh;
        Passthrough.Click += Refresh;
        Refresh();
        NativeWindowFrame.ConfigureDialog(this);
    }

    private void AddOption(Panel panel, ConfigurationSections section, string label, bool selected = true)
    {
        var option = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
            Margin = new Thickness(0, 5, 12, 5), IsChecked = selected };
        option.Click += Refresh;
        options.Add(section, option);
        panel.Children.Add(option);
    }

    private void AddMachine(ConfigurationMachine machine)
    {
        var p = machine.Profile;
        var match = machine.Match(local);
        var row = new DockPanel { Margin = new Thickness(0, 4, 10, 4) };
        var action = new TextBlock { Text = match == null ? "Add" : "Update", VerticalAlignment = VerticalAlignment.Center };
        action.SetResourceReference(ForegroundProperty, match == null ? "Accent" : "Warning");
        DockPanel.SetDock(action, Dock.Right);
        row.Children.Add(action);
        var label = new StackPanel();
        label.Children.Add(new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var detail = new TextBlock { Text = $"{p.ConnectionLabel}  ·  {p.Endpoint}", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        detail.SetResourceReference(ForegroundProperty, "Muted");
        label.Children.Add(detail);
        if (match != null && (match.Name != p.Name || match.Endpoint != p.Endpoint || match.Connection != p.Connection))
        {
            var current = new TextBlock { Text = $"On this PC  ·  {match.Name}  ·  {match.Endpoint}", FontSize = 12, TextWrapping = TextWrapping.Wrap };
            current.SetResourceReference(ForegroundProperty, "Warning");
            label.Children.Add(current);
        }
        var check = new CheckBox
        {
            Content = label, IsChecked = match == null, Margin = new Thickness(0, 2, 12, 2),
            ToolTip = string.Join("\n", new[] { p.Name, p.Endpoint, p.LibraryPath, p.DefaultCncFolder,
                p.Connection == ConnectionKind.Ftp ? p.Ftp.RemoteDirectory : null }.Where(s => !string.IsNullOrWhiteSpace(s)))
        };
        check.Click += Refresh;
        rows.Add((check, machine, match));
        row.Children.Add(check);
        MachineRows.Children.Add(row);
    }

    private void SelectAll(object sender, RoutedEventArgs e) => Select(true);
    private void ClearAll(object sender, RoutedEventArgs e) => Select(false);
    private void Select(bool value)
    {
        foreach (var option in options.Values) option.IsChecked = value;
        Connections.IsChecked = Folders.IsChecked = Passthrough.IsChecked = value;
        foreach (var row in rows) row.Check.IsChecked = value;
        Refresh();
    }

    private void ToggleMachines(object sender, RoutedEventArgs e)
    {
        foreach (var row in rows.Where(r => r.Check.IsEnabled)) row.Check.IsChecked = SelectMachines.IsChecked;
        Refresh();
    }

    private void Refresh(object? sender = null, RoutedEventArgs? args = null)
    {
        bool includeProfiles = Connections.IsChecked == true;
        bool existingOnly = Folders.IsChecked == true || (!file.ProfilesOnly && Passthrough.IsChecked == true);
        foreach (var row in rows) row.Check.IsEnabled = includeProfiles || (existingOnly && row.Local != null);
        int eligible = rows.Count(r => r.Check.IsEnabled);
        int count = rows.Count(r => r.Check.IsEnabled && r.Check.IsChecked == true);
        SelectMachines.IsEnabled = eligible > 0;
        SelectMachines.IsChecked = count == 0 ? false : count == eligible ? true : null;
        MachineNote.Text = includeProfiles
            ? "Updates match by ID or unique name and disconnect the selected machines. Passwords stay on this PC. Confirm DNC commissioning again after import."
            : "Only matching machines can receive folder or COM settings without a connection profile.";
        int selected = options.Values.Count(option => option.IsChecked == true);
        Summary.Text = $"{count} machine{(count == 1 ? "" : "s")}  ·  {selected} app setting{(selected == 1 ? "" : "s")}";
        Apply.IsEnabled = count + selected > 0;
    }

    private void Confirm(object sender, RoutedEventArgs e)
    {
        try
        {
            var sections = ConfigurationSections.None;
            foreach (var (section, option) in options) if (option.IsChecked == true) sections |= section;
            if (Connections.IsChecked == true) sections |= ConfigurationSections.Connections;
            if (Folders.IsChecked == true) sections |= ConfigurationSections.Folders;
            if (!file.ProfilesOnly && Passthrough.IsChecked == true) sections |= ConfigurationSections.Passthrough;
            var selected = rows.Where(r => r.Check.IsEnabled && r.Check.IsChecked == true).Select(r => r.Source);
            Selection = new ConfigurationImport(file, sections, selected, local);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            ThemedMessageDialog.ShowNotice(this, "Review import", ex.Message, warning: true);
        }
    }
}
