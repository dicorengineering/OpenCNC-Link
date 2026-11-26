using OpenCnc.Core;
using OpenCnc.Infrastructure;

namespace OpenCnc.Tests;
public class PersistenceAndProgramTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opencnc-tests-" + Guid.NewGuid());
    public PersistenceAndProgramTests() => Directory.CreateDirectory(directory);
    [Fact] public async Task ProfilesHistoryAndSettingsRoundTrip()
    {
        var store = new SqliteStore(Path.Combine(directory, "test.db"));
        var p = EngineTests.Profile(); await store.SaveAsync(p); await store.SaveAsync(p with { Name = "Lathe" });
        var loaded = Assert.Single(await store.LoadAsync()); Assert.Equal("Lathe", loaded.Name);
        var exported = ProfileJson.Export([loaded]); Assert.DoesNotContain("password", exported.ToLowerInvariant());
        Assert.Equal(loaded, Assert.Single(ProfileJson.Import(exported)));
        store.SetSetting("theme", "light"); Assert.Equal("light", store.GetSetting("theme"));
        await store.RecordAsync(new(Guid.NewGuid(), p.Id, p.Name, "test.nc", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "Send", "EstimatedSerialDrainComplete", 16, "Unconfirmed", "abc"));
        Assert.Single(await store.HistoryAsync(p.Id)); await store.DeleteAsync(p.Id); Assert.Empty(await store.LoadAsync());
    }
    [Fact] public async Task DefaultPreparationPreservesEveryByte()
    {
        var input = Path.Combine(directory, "in.nc"); var output = Path.Combine(directory, "out.nc");
        byte[] data = [0x25, 13, 10, 79, 49, 10, 65, 13, 0x25]; await File.WriteAllBytesAsync(input, data);
        await ProgramFiles.PrepareAsync(input, output, new()); Assert.Equal(data, await File.ReadAllBytesAsync(output));
    }
    [Theory] [InlineData(LineEnding.Cr, "\r")] [InlineData(LineEnding.Lf, "\n")] [InlineData(LineEnding.CrLf, "\r\n")]
    public async Task ExplicitTransformationChangesOnlySnapshot(LineEnding mode, string ending)
    {
        var input = Path.Combine(directory, "in.nc"); var output = Path.Combine(directory, "out.nc"); await File.WriteAllTextAsync(input, "O123\r\nG0\nM30");
        await ProgramFiles.PrepareAsync(input, output, new() { LineEnding = mode, AddPercentDelimiters = true });
        Assert.Equal($"%{ending}O123{ending}G0{ending}M30{ending}%{ending}", await File.ReadAllTextAsync(output)); Assert.Equal("O123\r\nG0\nM30", await File.ReadAllTextAsync(input));
    }
    [Fact] public async Task ValidationRejectsFlowCharactersAndUnrepresentableBytes()
    {
        var path = Path.Combine(directory, "bad.nc"); await File.WriteAllBytesAsync(path, [65, 0x13]);
        await Assert.ThrowsAsync<InvalidDataException>(() => ProgramFiles.InspectAsync(path, EngineTests.Profile()));
        await File.WriteAllBytesAsync(path, [0xff]); await Assert.ThrowsAsync<InvalidDataException>(() => ProgramFiles.InspectAsync(path, EngineTests.Profile()));
    }
    [Fact] public void ProgramExtensionsAreCaseInsensitiveAndScopedToTheProfile()
    {
        var dynapath = new MachineProfile { ProgramExtensions = "nc, *.tap, .NC" };
        var puma = new MachineProfile { ProgramExtensions = ".txt;.eia, *.*" };
        Assert.Equal([".nc", ".tap"], dynapath.GetProgramExtensions());
        Assert.True(dynapath.AllowsProgramFile("transfer.NC"));
        Assert.False(puma.AllowsProgramFile("transfer.NC"));
        Assert.True(puma.AllowsProgramFile("transfer.EIA"));
        Assert.False((puma with { ProgramExtensions = " " }).AllowsProgramFile("transfer.nc"));
    }

    [Fact] public async Task EditingPreservesOriginalLineEndingsAndWritesOnlyTheTransferCopy()
    {
        var source = Path.Combine(directory, "source.nc");
        var snapshot = Path.Combine(directory, "snapshot.nc");
        const string original = "%\rO1001\r(ORIGINAL)\r%\r";
        await File.WriteAllTextAsync(source, original);
        var document = await ProgramDocument.OpenAsync(source, EngineTests.Profile());
        Assert.Null(document.ReadOnlyReason);
        Assert.Null(document.EncodeEdits(document.Text));
        var draft = document.Text.Replace("ORIGINAL", "EDITED");
        await document.PrepareTransferAsync(snapshot, draft, new());
        Assert.Equal(original, await File.ReadAllTextAsync(source));
        Assert.Equal(original.Replace("ORIGINAL", "EDITED"), await File.ReadAllTextAsync(snapshot));
    }

    [Fact] public async Task UneditedTransferRejectsAFileChangedAfterReview()
    {
        var source = Path.Combine(directory, "source.nc");
        var snapshot = Path.Combine(directory, "snapshot.nc");
        await File.WriteAllTextAsync(source, "O1001\n(TEST)\n");
        var document = await ProgramDocument.OpenAsync(source, EngineTests.Profile());
        await File.WriteAllTextAsync(source, "O1002\n(TEST)\n");
        await Assert.ThrowsAsync<IOException>(() => document.PrepareTransferAsync(snapshot, document.Text, new()));
        Assert.False(File.Exists(snapshot));
    }

    [Fact] public async Task ATruncatedPreviewNeverBecomesTheTransferSource()
    {
        var source = Path.Combine(directory, "large.nc");
        var snapshot = Path.Combine(directory, "snapshot.nc");
        var original = new string('X', ProgramDocument.MaxEditableBytes + 1);
        await File.WriteAllTextAsync(source, original);
        var document = await ProgramDocument.OpenAsync(source, EngineTests.Profile());
        Assert.NotNull(document.ReadOnlyReason);
        Assert.Equal(32768, document.Text.Length);
        await document.PrepareTransferAsync(snapshot, document.Text, new());
        Assert.Equal(original, await File.ReadAllTextAsync(snapshot));
    }

    [Fact] public void WindowsCredentialsAreProtectedAndCanBeRecovered()
    {
        if (!OperatingSystem.IsWindows()) return;
        var store = new DpapiCredentialStore(directory); var id = Guid.NewGuid(); const string secret = "test-only-credential-123";
        store.Save(id, secret); Assert.Equal(secret, store.Load(id));
        Assert.DoesNotContain(secret, System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(directory, id + ".credential"))));
        store.Delete(id); Assert.Equal("", store.Load(id));
    }
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(directory, true); }
}
