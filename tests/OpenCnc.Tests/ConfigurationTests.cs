using System.Text.Json;
using OpenCnc.Core;
using OpenCnc.Infrastructure;
using static OpenCnc.Infrastructure.ConfigurationSections;

namespace OpenCnc.Tests;

public class ConfigurationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opencnc-config-" + Guid.NewGuid());
    private SqliteStore Store(string name) => new(Path.Combine(directory, name + ".db"));
    private readonly MachineProfile machine = new()
    {
        Name = "Lathe", Group = "Turning", Host = "127.0.0.1", Port = 4123,
        Serial = new() { BaudRate = 38400 }, Program = new() { Prefix = "ABC", Suffix = "XYZ" },
        LibraryPath = @"C:\Posted", DefaultCncFolder = "/parts", ProgramExtensions = ".T,.TXT",
        Ftp = new() { Username = "operator", RemoteDirectory = "/new" },
        DncCommissioned = true, DncLineStartEnabled = true, ConnectOnStartup = false
    };

    private ConfigurationFile Example()
    {
        var source = Store("source");
        source.SetSetting("legacy-com:" + machine.Id, "COM13");
        source.SetSetting("interrupted:" + machine.Id, "true");
        source.SetSetting("recent-programs:" + machine.Id, "private-program.nc");
        source.SetSetting("other", "unrelated");
        source.SetSetting("workspace:program-rows", "0.43");
        source.SetSetting("workspace:machines-collapsed", "1");
        source.SetSetting("workspace:editor-zoom", "130");
        source.SetSetting("theme", "light");
        source.SetSetting("connect-at-launch", "false");
        source.SetSetting("group", "false");
        source.SetSetting("view-mode", "advanced");
        source.SetSetting("focas-library", @"C:\Vendor\Fwlib64.dll");
        source.SetSetting("editor-colors:dark", """{"G0":"#908070"}""");
        source.SetSetting("editor-colors:light", """{"M3":"#123456"}""");
        var json = ConfigurationFile.Capture(source, [machine, new() { Name = "Mill", Connection = ConnectionKind.HeidenhainLsv2 }], true).Serialize();
        foreach (var word in new[] { "private-program", "password", "interrupted", "unrelated" })
            Assert.DoesNotContain(word, json, StringComparison.OrdinalIgnoreCase);
        return ConfigurationFile.Parse(json);
    }

    [Fact] public async Task SelectedMachineAndAppPreferencesRoundTrip()
    {
        var file = Example();
        var destination = Store("new");
        bool startup = false;
        var plan = new ConfigurationImport(file, Enum.GetValues<ConfigurationSections>().Aggregate((x,y) => x|y),
            file.Machines.Take(1), []);
        destination.ApplyConfiguration(plan, value => startup = value);
        var loaded = Assert.Single(await destination.LoadAsync());
        Assert.NotEqual(machine.Id, loaded.Id);
        Assert.Equal(machine with { Id = loaded.Id, DncCommissioned = false, DncLineStartEnabled = false }, loaded);
        var again = ConfigurationFile.Capture(destination, [loaded], startup);
        Assert.Equal("COM13", again.Machines[0].LegacyPort);
        Assert.Equal(file.Preferences, again.Preferences);
        Assert.Equal(file.Layout, again.Layout);
        Assert.True(JsonElement.DeepEquals(file.LightColors, again.LightColors));
        Assert.True(JsonElement.DeepEquals(file.DarkColors, again.DarkColors));
    }

    [Fact] public async Task SelectiveImportKeepsOtherSettingsAndLocalIdentity()
    {
        var file = Example();
        var destination = Store("existing");
        var local = machine with { Id = Guid.NewGuid(), Host = "other.local", LibraryPath = "old", Name = "LATHE" };
        await destination.SaveAsync(local);
        destination.SetSetting("legacy-com:" + local.Id, "COM8");
        destination.SetSetting("interrupted:" + local.Id, "true");
        destination.SetSetting("theme", "dark");
        var plan = new ConfigurationImport(file, Folders | LightColors, file.Machines, [local]);
        destination.ApplyConfiguration(plan, _ => throw new Exception());
        var result = Assert.Single(await destination.LoadAsync());
        Assert.Equal(local with { LibraryPath = machine.LibraryPath }, result);
        Assert.Equal("COM8", destination.GetSetting("legacy-com:" + local.Id));
        Assert.Equal("true", destination.GetSetting("interrupted:" + local.Id));
        Assert.Equal("dark", destination.GetSetting("theme"));
        Assert.Equal("", destination.GetSetting("editor-colors:dark"));
        Assert.Contains("#123456", destination.GetSetting("editor-colors:light"));
    }

    [Fact] public async Task LegacyImportsUpdateOnlySelectedConnections()
    {
        var file = ConfigurationFile.Parse(ProfileJson.Export([machine]));
        Assert.True(file.ProfilesOnly);
        var destination = Store("legacy");
        var local = machine with { LibraryPath = "keep", Port = 1234 };
        await destination.SaveAsync(local);
        destination.ApplyConfiguration(new(file, Connections, file.Machines, [local]), _ => throw new Exception());
        var result = Assert.Single(await destination.LoadAsync());
        Assert.Equal(machine.Port, result.Port);
        Assert.Equal("keep", result.LibraryPath);
        Assert.False(result.DncCommissioned);
    }

    [Fact] public async Task FailureRollsBackProfilesAndSettings()
    {
        var file = Example();
        var destination = Store("rollback");
        var plan = new ConfigurationImport(file, Connections | Theme | SignIn, file.Machines, []);
        Assert.Throws<IOException>(() => destination.ApplyConfiguration(plan, _ => throw new IOException()));
        Assert.Empty(await destination.LoadAsync());
        Assert.Equal("", destination.GetSetting("theme"));
    }

    [Fact] public void RejectsUnsupportedAndMalformedConfigurations()
    {
        var file = Example();
        Assert.Throws<InvalidDataException>(() => ConfigurationFile.Parse(file.Serialize().Replace("\"Version\": 1", "\"Version\": 10")));
        Assert.Throws<InvalidDataException>(() => ConfigurationFile.Parse(new EditorColorSettings().Serialize()));
        Assert.Throws<InvalidDataException>(() => ConfigurationFile.Parse("[null]"));
        Assert.Throws<InvalidDataException>(() => ConfigurationFile.Parse(ProfileJson.Export([machine, machine])));
        Assert.Throws<InvalidOperationException>(() => new ConfigurationImport(file, None, [], []));
        Assert.Throws<InvalidDataException>(() => ConfigurationFile.Parse(file.Serialize().Replace("editor-zoom", "interrupted")));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}
