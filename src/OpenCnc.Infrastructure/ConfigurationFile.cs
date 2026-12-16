using OpenCnc.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenCnc.Infrastructure;

public sealed record ConfigurationMachine(MachineProfile Profile, string? LegacyPort)
{
    public MachineProfile? Match(IEnumerable<MachineProfile> local)
    {
        var sameId = local.FirstOrDefault(p => p.Id == Profile.Id);
        if (sameId != null) return sameId;
        var byName = local.Where(p => p.Name.Trim().Equals(Profile.Name.Trim(), StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return byName.Length == 1 ? byName[0] : null;
    }

    public MachineProfile Merge(MachineProfile? local, bool connections, bool folders)
    {
        if (local == null && !connections)
            throw new InvalidOperationException("Include connection settings to add a machine.");
        var target = local ?? new MachineProfile();
        var result = connections ? Profile with
        {
            Id = target.Id, DncCommissioned = false, DncLineStartEnabled = false
        } : target;
        // The Mazak HD I/O share and native browser root identify the connection itself.
        var defaults = folders ? Profile : target;
        result = result with
        {
            LibraryPath = defaults.LibraryPath,
            DefaultCncFolder = defaults.DefaultCncFolder,
            Ftp = result.Ftp with { RemoteDirectory = defaults.Ftp.RemoteDirectory }
        };
        result.Validate();
        return result;
    }
}

public sealed record ConfigurationPreferences(string Theme, bool AdvancedMode, bool GroupMachines,
    bool ConnectAtLaunch, bool LaunchAtSignIn, string FocasLibrary);

public sealed record ConfigurationFile(string Format, int Version, ConfigurationMachine[] Machines,
    ConfigurationPreferences? Preferences, Dictionary<string, double>? Layout, JsonElement LightColors, JsonElement DarkColors)
{
    public const int MaxBytes = 8 * 1024 * 1024;
    private const string FormatName = "OpenCNCLink.Configuration";
    private static readonly JsonSerializerOptions Json = new(ProfileJson.Options)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        IgnoreReadOnlyProperties = true
    };

    [JsonIgnore] public bool ProfilesOnly => Preferences == null;
    private static readonly Dictionary<string, (double Default, double Min, double Max)> LayoutKeys = new()
    {
        ["machines"] = (0, 0, 420),
        ["machines-collapsed"] = (0, 0, 1),
        ["show-pc-files"] = (1, 0, 1),
        ["show-cnc-files"] = (1, 0, 1),
        ["editor-zoom"] = (100, 85, 175),
        ["cnc-columns"] = (0.52, 0.1, 0.85),
        ["cnc-rows"] = (0.53, 0.1, 0.85),
        ["program-columns"] = (0.32, 0.1, 0.85),
        ["program-rows"] = (0.38, 0.1, 0.85)
    };

    public static ConfigurationFile Capture(SqliteStore store, IEnumerable<MachineProfile> profiles, bool launchAtSignIn)
    {
        bool Flag(string key) => store.GetSetting(key, "true") == "true";
        JsonElement Colors(string theme) => JsonSerializer.Deserialize<JsonElement>(
            EditorColorSettings.ReadStored(store.GetSetting("editor-colors:" + theme, "{}")).Serialize());
        var preferences = new ConfigurationPreferences(store.GetSetting("theme", "dark"),
            store.GetSetting("view-mode", "basic") == "advanced", Flag("group"), Flag("connect-at-launch"),
            launchAtSignIn, store.GetSetting("focas-library"));
        var layout = new Dictionary<string, double>();
        foreach (var (key, range) in LayoutKeys)
        {
            var value = store.GetSetting("workspace:" + key);
            layout[key] = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) && double.IsFinite(size)
                ? Math.Clamp(size, range.Min, range.Max) : range.Default;
        }
        return new(FormatName, 1, profiles.Select(p => new ConfigurationMachine(p, store.GetSetting("legacy-com:" + p.Id))).ToArray(),
            preferences, layout, Colors("light"), Colors("dark"));
    }

    public string Serialize()
    {
        Validate();
        string text = JsonSerializer.Serialize(this, Json);
        CheckSize(text);
        return text;
    }

    public static ConfigurationFile Parse(string text)
    {
        CheckSize(text);
        if (text.AsSpan().TrimStart().StartsWith("["))
        {
            var profiles = JsonSerializer.Deserialize<MachineProfile[]>(text, Json)!;
            var machines = profiles.Select(p => new ConfigurationMachine(p, null)).ToArray();
            ValidateMachines(machines);
            return new(FormatName, 0, machines, null, null, default, default);
        }

        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Format", out var format)
            || format.ValueKind != JsonValueKind.String || format.GetString() != FormatName)
            throw new InvalidDataException("Choose an OpenCNC Link configuration or a machine profile export. For a color preset, use Editor colors.");
        if (!root.TryGetProperty("Version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out int number) || number != 1)
            throw new InvalidDataException("This configuration version is unsupported. Check for an OpenCNC Link update.");
        var file = root.Deserialize<ConfigurationFile>(Json)!;
        file.Validate();
        return file;
    }

    private static void CheckSize(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes) throw new InvalidDataException("The configuration exceeds 8 MiB.");
    }

    private void Validate()
    {
        if (Format != FormatName || Version != 1 || Preferences == null || Preferences.Theme is not ("light" or "dark")
            || Layout == null || Layout.Count != LayoutKeys.Count)
            throw new InvalidDataException("The OpenCNC Link configuration is incomplete.");
        foreach (var (key, range) in LayoutKeys)
        {
            if (!Layout.TryGetValue(key, out double value) || !double.IsFinite(value) || value < range.Min || value > range.Max)
                throw new InvalidDataException("Invalid workspace setting for " + key + ".");
        }
        ValidateMachines(Machines);
        EditorColorSettings.Parse(LightColors.GetRawText());
        EditorColorSettings.Parse(DarkColors.GetRawText());
    }

    private static void ValidateMachines(ConfigurationMachine[] machines)
    {
        if (machines.Length > 1000 || machines.Any(m => m?.Profile == null) ||
            machines.Select(m => m.Profile.Id).Distinct().Count() != machines.Length)
            throw new InvalidDataException("The export contains invalid or duplicate machines, or more than 1,000 profiles.");
        foreach (var machine in machines)
        {
            machine.Profile.Validate();
            if (!Enum.IsDefined(machine.Profile.Program.LineEnding) ||
                machine.LegacyPort is { Length: > 0 } port && (port.Length > 12 || !port.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                    || port.Length == 3 || !port.Skip(3).All(char.IsAsciiDigit)))
                throw new InvalidDataException($"Check the program or COM settings for {machine.Profile.Name}.");
        }
    }
}
