using System.Globalization;
using OpenCnc.Core;

namespace OpenCnc.Infrastructure;

[Flags]
public enum ConfigurationSections
{
    None = 0, Connections = 1, Folders = 2, Passthrough = 4, Theme = 8, Mode = 16,
    Grouping = 32, ConnectAtLaunch = 64, SignIn = 128, Runtime = 256, Layout = 512,
    LightColors = 1024, DarkColors = 2048
}

public sealed record MachineChange(MachineProfile? Previous, MachineProfile Profile, string? LegacyPort);

public sealed class ConfigurationImport
{
    public ConfigurationSections Sections { get; }
    public IReadOnlyList<MachineChange> Machines { get; }
    public bool? LaunchAtSignIn { get; }
    internal Dictionary<string, string> Settings { get; } = new();

    public ConfigurationImport(ConfigurationFile file, ConfigurationSections sections,
        IEnumerable<ConfigurationMachine> selected, IReadOnlyList<MachineProfile> local)
    {
        Sections = sections;
        bool Has(ConfigurationSections option) => sections.HasFlag(option);
        if (file.Preferences is { } prefs)
        {
            if (Has(ConfigurationSections.Theme)) Settings["theme"] = prefs.Theme;
            if (Has(ConfigurationSections.Mode)) Settings["view-mode"] = prefs.AdvancedMode ? "advanced" : "basic";
            if (Has(ConfigurationSections.Grouping)) Settings["group"] = prefs.GroupMachines ? "true" : "false";
            if (Has(ConfigurationSections.ConnectAtLaunch)) Settings["connect-at-launch"] = prefs.ConnectAtLaunch ? "true" : "false";
            if (Has(ConfigurationSections.SignIn)) LaunchAtSignIn = prefs.LaunchAtSignIn;
            if (Has(ConfigurationSections.Runtime)) Settings["focas-library"] = prefs.FocasLibrary;
            if (Has(ConfigurationSections.LightColors)) Settings["editor-colors:light"] = EditorColorSettings.Parse(file.LightColors.GetRawText()).Serialize();
            if (Has(ConfigurationSections.DarkColors)) Settings["editor-colors:dark"] = EditorColorSettings.Parse(file.DarkColors.GetRawText()).Serialize();
            if (Has(ConfigurationSections.Layout))
                foreach (var (key, value) in file.Layout!) Settings["workspace:" + key] = value.ToString(CultureInfo.InvariantCulture);
        }

        List<MachineChange> changes = [];
        var destinations = new HashSet<Guid>();
        bool connections = Has(ConfigurationSections.Connections), folders = Has(ConfigurationSections.Folders);
        foreach (var item in selected)
        {
            var match = item.Match(local);
            string? port = Has(ConfigurationSections.Passthrough) ? item.LegacyPort : null;
            if (!connections && !folders && port == null) continue;
            if (!connections && match == null) continue;
            if (!connections && folders && match?.Connection != item.Profile.Connection)
                throw new InvalidOperationException($"The connection type for {item.Profile.Name} differs. Review the profile before importing its folders.");
            var profile = item.Merge(match, connections, folders);
            if (!destinations.Add(profile.Id))
                throw new InvalidOperationException($"Two selections would update {profile.Name}. Select only one of them.");
            if (port != null) Settings["legacy-com:" + profile.Id] = port;
            changes.Add(new(match, profile, port));
        }
        Machines = changes;
        if (changes.Count == 0 && Settings.Count == 0 && LaunchAtSignIn == null)
            throw new InvalidOperationException("Select at least one setting or machine to import.");
    }
}
