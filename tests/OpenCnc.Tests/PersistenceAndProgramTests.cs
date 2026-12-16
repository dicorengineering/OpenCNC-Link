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

    [Theory]
    [InlineData("\r\n", true)]
    [InlineData("\r", false)]
    [InlineData("\n", true)]
    public async Task ExplicitSavePreservesSetupAndLineEndingsAndRefreshesSource(string ending, bool report)
    {
        var profile = EngineTests.Profile();
        string path = Path.Combine(directory, report ? "posted.T" : "fixture.nc");
        string prefix = report ? "[   TOOL 1\r\n[ fixture.P\r\n" : "";
        string body = string.Join(ending, "%", "O1001", "(FIXTURE)", "%", "");
        await File.WriteAllTextAsync(path, prefix + body);
        var original = await ProgramDocument.OpenAsync(path, profile);
        var edited = original.Text.Replace("1001", "2002");
        var saved = await original.SaveEditsAsync(edited, profile);
        Assert.Equal(path, saved.Path);
        Assert.False(saved.HasEdits(edited));
        Assert.NotEqual(original.Inspection.Sha256, saved.Inspection.Sha256);
        Assert.Equal(prefix + body.Replace("1001", "2002"), await File.ReadAllTextAsync(path));
        var snapshot = Path.Combine(directory, "snapshot");
        await saved.PrepareTransferAsync(snapshot, saved.Text, new ProgramOptions());
        Assert.Equal(body.Replace("1001", "2002"), await File.ReadAllTextAsync(snapshot));
        await saved.SaveEditsAsync(original.Text, profile);
        Assert.Equal(prefix + body, await File.ReadAllTextAsync(path));
    }

    [Fact] public async Task SaveProtectsExternalChangesEvenWhenFileSizeIsUnchanged()
    {
        var profile = EngineTests.Profile();
        string path = Path.Combine(directory, "shared.nc");
        await File.WriteAllTextAsync(path, "O1001\n");
        var opened = await ProgramDocument.OpenAsync(path, profile);
        await File.WriteAllTextAsync(path, "O2002\n");
        await Assert.ThrowsAsync<IOException>(() => opened.SaveEditsAsync("O3003\n", profile));
        Assert.Equal("O2002\n", await File.ReadAllTextAsync(path));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact] public async Task SaveRejectsReadOnlyOrInvalidEditsWithoutChangingOriginal()
    {
        var profile = EngineTests.Profile();
        string path = Path.Combine(directory, "test.T");
        const string original = "[ TOOL 1\r\nO1001\r\n%\r\n";
        await File.WriteAllTextAsync(path, original);
        var opened = await ProgramDocument.OpenAsync(path, profile);
        foreach (string invalid in new[] { "", "%\r\n", "O1001\0" })
            await Assert.ThrowsAsync<InvalidDataException>(() => opened.SaveEditsAsync(invalid, profile));
        Assert.Equal(original, await File.ReadAllTextAsync(path));
        await File.WriteAllTextAsync(path, "O1001\n%\r\n");
        var mixed = await ProgramDocument.OpenAsync(path, profile);
        await Assert.ThrowsAsync<InvalidOperationException>(() => mixed.SaveEditsAsync("O1234", profile));
        Assert.Equal("O1001\n%\r\n", await File.ReadAllTextAsync(path));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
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

    [Fact] public async Task BinaryProgramCanBeOpenedWithoutAllowingAnIncompatibleSerialTransfer()
    {
        var profile = EngineTests.Profile() with
        {
            ProgramExtensions = ".nc,.l",
            Serial = new SerialSettings { DataBits = 7, FlowControl = SerialFlow.XonXoff }
        };
        var path = Path.Combine(directory, "source.L");
        byte[] payload = [0x01, 0x00, 0x80, 0x11, 0x13, 0x45];
        await File.WriteAllBytesAsync(path, payload);

        Assert.True(profile.AllowsProgramFile(path));
        var document = await ProgramDocument.OpenAsync(path, profile);
        Assert.True(document.IsBinary);
        Assert.NotNull(document.ReadOnlyReason);
        Assert.Empty(document.Text);
        string issue = Assert.IsType<string>(document.Inspection.GetSerialTransferIssue(profile));
        Assert.Contains("7-bit", issue);
        Assert.Contains("XON/XOFF", issue);
        await Assert.ThrowsAsync<InvalidDataException>(() => ProgramFiles.InspectAsync(path, profile));
        Assert.Null(document.Inspection.GetSerialTransferIssue(profile with { Connection = ConnectionKind.Ftp }));

        var snapshot = Path.Combine(directory, "snapshot.L");
        await document.PrepareTransferAsync(snapshot, "unused draft", new() { AddPercentDelimiters = true });
        Assert.Equal(payload, await File.ReadAllBytesAsync(snapshot));
    }

    [Fact] public async Task PlainTextLProgramCanUseTheExistingSerialTransferPath()
    {
        var profile = EngineTests.Profile() with { ProgramExtensions = ".nc,.l" };
        var path = Path.Combine(directory, "text.L");
        await File.WriteAllBytesAsync(path, "%\r\nO1001\r\n(TEST)\r\n%\r\n"u8.ToArray());
        var document = await ProgramDocument.OpenAsync(path, profile);
        Assert.True(profile.AllowsProgramFile(path));
        Assert.False(document.IsBinary);
        Assert.Null(document.ReadOnlyReason);
        Assert.Null(document.Inspection.GetSerialTransferIssue(profile));
        await ProgramFiles.InspectAsync(path, profile);
    }

    [Fact] public async Task GZeroSourceOpensAsReadableSourceAndCannotBecomeATransfer()
    {
        var path = Path.Combine(directory, "lathe-source.L");
        var record = Enumerable.Repeat((byte)' ', 128).ToArray();
        record[0] = 1;
        record[1] = 0;
        record[2] = 17;
        "MAT'L    fixture_"u8.CopyTo(record.AsSpan(3));
        "5.0  "u8.CopyTo(record.AsSpan(123));
        await File.WriteAllBytesAsync(path, [.. record, .. record]);

        var profile = EngineTests.Profile();
        var document = await ProgramDocument.OpenAsync(path, profile);
        Assert.True(document.IsGZeroLatheSource);
        Assert.Equal("MAT'L    fixture", document.Text);
        Assert.NotNull(document.ReadOnlyReason);
        Assert.Contains("post processor", document.GetTransferIssue(profile));
        var snapshot = Path.Combine(directory, "snapshot");
        await Assert.ThrowsAsync<InvalidDataException>(() => document.PrepareTransferAsync(snapshot, document.Text, new()));
        Assert.False(File.Exists(snapshot));
    }

    [Theory]
    [InlineData("\r\n", false)]
    [InlineData("\r", true)]
    [InlineData("\n", true)]
    public async Task PostedGZeroProgramSendsOnlyTheProgramPart(string ending, bool transform)
    {
        var path = Path.Combine(directory, "posted.T");
        var snapshot = Path.Combine(directory, "snapshot");
        string code = string.Join(ending, "%", "O1001", "(CNC FILE FIXTURE)", "%", "");
        string file = "[  TOOL fixture" + ending + "    description" + ending + "[ fixture.p" + ending + code;
        await File.WriteAllTextAsync(path, file);

        var profile = EngineTests.Profile();
        var document = await ProgramDocument.OpenAsync(path, profile);
        Assert.True(document.HasGZeroSetupReport);
        Assert.Null(document.GetTransferIssue(profile));
        Assert.StartsWith("%\r\nO1001", document.Text);
        await document.PrepareTransferAsync(snapshot, document.Text, new() { AddPercentDelimiters = transform });
        Assert.Equal(code, await File.ReadAllTextAsync(snapshot));
        Assert.Equal(file, await File.ReadAllTextAsync(path));
    }

    [Theory]
    [InlineData("O1001\r\n(CNC FILE FIXTURE)\r\nM30\r\n%\r\n", true)]
    [InlineData("%\r\n", false)]
    public async Task PostedGZeroProgramDoesNotMistakeItsClosingPercentForTheStart(string body, bool complete)
    {
        var path = Path.Combine(directory, "posted.T");
        var snapshot = Path.Combine(directory, "snapshot");
        string source = "[ %O1001\r\n[   TOOL 1\r\n[ var + C:\\LATHE\\DAT\\fixture.P\r\n" + body;
        await File.WriteAllTextAsync(path, source);

        var profile = EngineTests.Profile();
        var document = await ProgramDocument.OpenAsync(path, profile);
        if (complete)
        {
            Assert.Equal(body, document.Text);
            Assert.Null(document.GetTransferIssue(profile));
            await document.PrepareTransferAsync(snapshot, document.Text, new());
            Assert.Equal(body, await File.ReadAllTextAsync(snapshot));
            Assert.Equal(source, await File.ReadAllTextAsync(path));
        }
        else
        {
            Assert.Contains("No program blocks found", document.GetTransferIssue(profile));
            await Assert.ThrowsAsync<InvalidDataException>(() => document.PrepareTransferAsync(snapshot, document.Text, new()));
            Assert.False(File.Exists(snapshot));
        }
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
