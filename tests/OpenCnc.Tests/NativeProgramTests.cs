using System.Text;
using OpenCnc.Core;
using OpenCnc.Infrastructure;

namespace OpenCnc.Tests;

public class NativeProgramTests
{
    [Fact]
    public async Task FocasRetriesBackpressureWithoutReplayingAcceptedBytesAndSurfacesFinishError()
    {
        var path = Path.GetTempFileName();
        try
        {
            var data = "%\nO1001 (communication fixture)\nM30\n%\n"u8.ToArray();
            await File.WriteAllBytesAsync(path, data);
            var session = new FocasFixture { WriteCompletionCode = 5, ErrorDetail = 4 };
            var adapter = new FocasProgramTransfer(FanucProfile(), () => session);
            int accepted = 0;
            var error = await Assert.ThrowsAsync<IOException>(() => adapter.UploadToCurrentFolderAsync(path, default, () => { }, count => accepted = count));
            Assert.Contains("finalize", error.Message);
            Assert.Contains("detail 4", error.Message);
            Assert.Contains("already exists", error.Message);
            Assert.Equal("\nO1001 (communication fixture)\nM30\n%"u8.ToArray(), session.Written);
            Assert.Equal(session.Written.Count, accepted);
            Assert.True(session.Closed);
            Assert.Equal(1, session.StallCount);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(1001, true)]
    [InlineData(1002, false)]
    public async Task FocasOnlyPromotesDownloadForRequestedProgram(int requested, bool matches)
    {
        var directory = Directory.CreateTempSubdirectory("opencnc-native-tests-");
        var path = Path.Combine(directory.FullName, "received.nc");
        try
        {
            var payload = "%\nO1001\nM30\n%"u8.ToArray();
            var adapter = new FocasProgramTransfer(FanucProfile(), () => new FocasFixture { Returned = payload });
            var operation = adapter.DownloadAsync($"O{requested}", path, default);
            if (matches)
            {
                await operation;
                Assert.Equal(payload, await File.ReadAllBytesAsync(path));
            }
            else
            {
                await Assert.ThrowsAsync<IOException>(() => operation);
                Assert.False(File.Exists(path));
                Assert.Single(directory.GetFiles("*.partial-*"));
            }
        }
        finally
        {
            foreach (var file in directory.GetFiles()) file.Delete();
            directory.Delete();
        }
    }

    [Theory]
    [InlineData("%\n(NAMED PROGRAM)\nM30\n%", 0, true)]
    [InlineData("%\n(NAMED PROGRAM)\nM30\n%", 7, false)]
    [InlineData("%\n(NAMED PROGRAM)\nM30\n", 0, false)]
    public async Task FocasSavesNamedMemoryProgramsAfterACompleteDownload(string text, short completionCode, bool complete)
    {
        const string name = "NAMED_PROGRAM";
        const string remote = "//CNC_MEM/USER/PATH1/JOBS/" + name;
        var directory = Directory.CreateTempSubdirectory("opencnc-native-tests-");
        var destination = Path.Combine(directory.FullName, name + ".nc");
        var payload = Encoding.ASCII.GetBytes(text);
        var session = new FocasFixture { Returned = payload, ReadCompletionCode = completionCode };
        var adapter = new FocasProgramTransfer(FanucProfile(), () => session);
        var program = new FocasDirectoryEntry(name, remote, false, null, "", true);
        try
        {
            var download = adapter.DownloadMemoryProgramAsync(program, destination, default);
            if (complete)
            {
                await download;
                Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
                Assert.Empty(directory.GetFiles("*.partial-*"));
            }
            else
            {
                await Assert.ThrowsAsync<IOException>(() => download);
                Assert.False(File.Exists(destination));
                Assert.Single(directory.GetFiles("*.partial-*"));
            }
            Assert.Equal(remote, session.ReadPath);
            Assert.True(session.ReadFinished);
            Assert.True(session.Closed);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task FocasDirectoryReadsEveryPageAndMarksRestrictedFiles()
    {
        var rows = Enumerable.Range(1, 34).Select(number => new FocasFolderItem(1, 120, 0, $"O{number:D4}", "Fixture")).ToList();
        rows.Add(new(0, 0, 0, "USER", ""));
        rows.Add(new(1, 15, 8, "DATA", "Non-program data"));
        var session = new FocasFixture { Entries = rows.ToArray() };
        var adapter = new FocasProgramTransfer(FanucProfile(), () => session);

        var listed = await adapter.ListMemoryAsync(FocasProgramTransfer.MemoryRoot, default);

        Assert.Equal(36, listed.Count);
        Assert.Equal([0, 16, 32], session.DirectoryOffsets);
        Assert.Equal("//CNC_MEM/USER/", listed[0].FullPath);
        Assert.True(listed[0].IsDirectory);
        Assert.False(Assert.Single(listed, entry => entry.Name == "DATA").CanOpen);
    }

    [Fact]
    public async Task FocasPreviewUsesTheExactFolderPathAndClosesTheRead()
    {
        const string path = "//CNC_MEM/USER/PATH2/O1001";
        var session = new FocasFixture { Returned = "%\nO1001\nM30\n%"u8.ToArray() };
        var adapter = new FocasProgramTransfer(FanucProfile(), () => session);
        var program = new FocasDirectoryEntry("O1001", path, false, 13, "", true);

        var preview = await adapter.PreviewMemoryProgramAsync(program, default);

        Assert.Equal(path, session.ReadPath);
        Assert.False(preview.Truncated);
        Assert.Contains("O1001", preview.Text);
        Assert.True(session.ReadFinished);
        Assert.True(session.Closed);
    }

    [Fact]
    public async Task FocasFolderUploadChecksDuplicatesBeforeWriting()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "%\nO1001\nM30\n%\n");
            var session = new FocasFixture { Entries = [new(1, 80, 0, "O00001001", "Existing")] };
            var adapter = new FocasProgramTransfer(FanucProfile(), () => session);
            bool marked = false;
            await Assert.ThrowsAsync<IOException>(() => adapter.UploadToMemoryFolderAsync(path, "//CNC_MEM/USER/PATH1/", default, () => marked = true));
            Assert.False(marked);
            Assert.Null(session.WritePath);
            Assert.Empty(session.Written);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("%\nO1001\nM30\n%\n")]
    [InlineData("O1001\r\nM30\r\n%\r\n")]
    [InlineData("\r\n \t\r\n% \r\nO1001\r\nM30\r\n%\x1A\r\n")]
    [InlineData("\uFEFF%O1001\rM30%")]
    public async Task FocasFolderUploadSendsTheConfirmedFolderAndFocasFraming(string source)
    {
        var path = Path.GetTempFileName();
        try
        {
            const string folder = "//CNC_MEM/USER/PATH2/";
            await File.WriteAllTextAsync(path, source);
            var session = new FocasFixture();
            var adapter = new FocasProgramTransfer(FanucProfile(), () => session);
            await adapter.UploadToMemoryFolderAsync(path, folder, default, () => Assert.Null(session.WritePath));
            Assert.Equal(folder, session.WritePath);
            Assert.Equal("\nO1001\nM30\n%"u8.ToArray(), session.Written);
            Assert.Equal(Encoding.UTF8.GetBytes(source), await File.ReadAllBytesAsync(path));
            Assert.True(session.Closed);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void FocasReportsTheExtraMarkerWhenTheProgramHasATrailingPercent()
    {
        var failure = Assert.Throws<ArgumentException>(() => FocasProgramTransfer.ValidateProgram("%\nO1001\nM30\n%\n%"u8.ToArray()));
        Assert.Contains("extra %", failure.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FocasSavedNamedProgramCanUploadToExplicitFolderWithDuplicateCheck(bool exists)
    {
        const string folder = "//CNC_MEM/USER/PATH1/";
        const string identity = "TEST_PROGRAM";
        var dir = Directory.CreateTempSubdirectory("opencnc-focas-named-");
        string fixture = Path.Combine(dir.FullName, "different-local-filename.nc");
        const string exported = "%\n<TEST_PROGRAM> \n(Fixture)\nM30\n%";
        var download = new FocasProgramTransfer(FanucProfile(), () => new FocasFixture { Returned = Encoding.ASCII.GetBytes(exported) });
        var session = new FocasFixture { Entries = exists ? [new(1, 50, 0, identity.ToLowerInvariant(), "")] : [] };
        var adapter = new FocasProgramTransfer(FanucProfile(), () => session);
        try
        {
            await download.DownloadMemoryProgramAsync(new(identity, folder + identity, false, null, "", true), fixture, default);
            var inspected = await ProgramDocument.OpenAsync(fixture, FanucProfile());
            Assert.Equal(identity, inspected.Inspection.ProgramName);
            Assert.DoesNotContain(inspected.Inspection.Warnings, warning => warning.Contains("O-number"));
            if (exists)
            {
                var error = await Assert.ThrowsAsync<IOException>(() => adapter.UploadToMemoryFolderAsync(fixture, folder, default));
                Assert.Contains("already exists", error.Message);
                Assert.Empty(session.Written);
            }
            else
            {
                await adapter.UploadToMemoryFolderAsync(fixture, folder, default);
                Assert.Equal(folder, session.WritePath);
                Assert.Equal("\n<TEST_PROGRAM> \n(Fixture)\nM30\n%"u8.ToArray(), session.Written);
                Assert.Equal(exported, await File.ReadAllTextAsync(fixture));
            }
        }
        finally { File.Delete(fixture); dir.Delete(); }
    }

    [Theory]
    [InlineData("O1001\nM30\n")]
    [InlineData("O1001\nM30\n%\nO1002\nM30\n%\n")]
    public async Task FocasRejectsIncompleteOrMultipleProgramsBeforeOpeningTheSdk(string source)
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, source);
            var adapter = new FocasProgramTransfer(FanucProfile(), () => throw new InvalidOperationException("The SDK should not open."));
            await Assert.ThrowsAsync<ArgumentException>(() => adapter.UploadAsync(path, "fixture.nc", default));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task FocasPreviewHonorsProtectionReportedAtFinalization()
    {
        const string path = "//CNC_MEM/USER/PATH1/O9001";
        var fixture = new FocasFixture { Returned = "%\n%\n"u8.ToArray(), ReadCompletionCode = 7 };
        var adapter = new FocasProgramTransfer(FanucProfile(), () => fixture);
        var program = new FocasDirectoryEntry("O9001", path, false, 4, "", true);

        var failure = await Assert.ThrowsAsync<IOException>(() => adapter.PreviewMemoryProgramAsync(program, default));

        Assert.Contains("status 7", failure.Message);
        Assert.True(fixture.Closed);
    }

    [Theory]
    [InlineData("//DATA_SV/PC/")]
    [InlineData("//CNC_MEM/USER/../")]
    [InlineData("//CNC_MEM/USER/O1001")]
    public async Task FocasDirectoryRejectsPathsOutsideTheMemoryBrowser(string path)
    {
        var adapter = new FocasProgramTransfer(FanucProfile(), () => throw new InvalidOperationException("The SDK should not open."));
        await Assert.ThrowsAsync<ArgumentException>(() => adapter.ListMemoryAsync(path, default));
    }

    [Theory]
    [InlineData("O1001")]
    [InlineData("NAMED_PROGRAM")]
    public async Task FocasDeletesOnlyTheSelectedProgramByItsFullPath(string name)
    {
        const string folder = "//CNC_MEM/USER/PATH2/JOBS/";
        var fixture = new FocasFixture { Entries = [new(1, 42, 0, name, "fixture"), new(1, 42, 0, "OTHER", "")] };
        var adapter = new FocasProgramTransfer(FanucProfile(), () => fixture);
        await adapter.DeleteMemoryProgramAsync(new(name, folder + name, false, 42, "fixture", true), default);
        Assert.Equal([folder + name], fixture.Deleted);
        Assert.True(fixture.Closed);
    }

    [Theory]
    [InlineData("//CNC_MEM/USER/JOBS/", true, true)]
    [InlineData("//CNC_MEM/USER/O1001", false, false)]
    [InlineData("//CNC_MEM/USER/*.NC", false, true)]
    [InlineData("//DATA_SV/USER/O1001", false, true)]
    public async Task FocasDeleteRejectsFoldersRestrictedAndInvalidPathsBeforeOpeningSdk(string path, bool directory, bool accessible)
    {
        var adapter = new FocasProgramTransfer(FanucProfile(), () => throw new InvalidOperationException("The SDK should not open."));
        await Assert.ThrowsAsync<ArgumentException>(async () => await adapter.DeleteMemoryProgramAsync(new("fixture", path, directory, 42, "", accessible), default));
    }

    [Fact]
    public async Task FocasDeleteRechecksTheListedProgramAndReportsControllerRefusal()
    {
        const string path = "//CNC_MEM/USER/PATH1/O1001";
        var entry = new FocasDirectoryEntry("O1001", path, false, 42, "", true);
        var changed = new FocasFixture { Entries = [new(1, 99, 0, "O1001", "")] };
        var denied = new FocasFixture { Entries = [new(1, 42, 0, "O1001", "")], DeleteStatus = 5, ErrorDetail = 5 };

        var stale = await Assert.ThrowsAsync<IOException>(() => new FocasProgramTransfer(FanucProfile(), () => changed).DeleteMemoryProgramAsync(entry, default));
        Assert.Contains("changed or is unavailable", stale.Message);
        Assert.Empty(changed.Deleted);
        var refused = await Assert.ThrowsAsync<IOException>(() => new FocasProgramTransfer(FanucProfile(), () => denied).DeleteMemoryProgramAsync(entry, default));
        Assert.Contains("selected at the CNC", refused.Message);
        Assert.Equal([path], denied.Deleted);
    }

    [Fact]
    public async Task FocasFolderCreationUsesOneChildAndRejectsDuplicateNames()
    {
        const string parent = "//CNC_MEM/USER/PATH1/";
        var fixture = new FocasFixture { Entries = [new(0, 0, 0, "Existing", "")] };
        var adapter = new FocasProgramTransfer(FanucProfile(), () => fixture);
        await Assert.ThrowsAsync<IOException>(() => adapter.CreateFolderAsync(parent, "existing", default));
        Assert.Empty(fixture.Created);
        Assert.Equal(parent + "New jobs/", await adapter.CreateFolderAsync(parent, "New jobs", default));
        Assert.Equal([parent + "New jobs/"], fixture.Created);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FocasFolderRemovalChecksForContentsBeforeDeleting(bool hasContents)
    {
        const string parent = "//CNC_MEM/USER/PATH1/";
        const string child = parent + "JOBS/";
        var fixture = new FocasFixture
        {
            FolderContents = new()
            {
                [parent] = [new(0, 0, 0, "JOBS", "")],
                [child] = hasContents ? [new(1, 41, 2, "O1001", "")] : []
            }
        };
        var adapter = new FocasProgramTransfer(FanucProfile(), () => fixture);
        var entry = new FocasDirectoryEntry("JOBS", child, true, null, "", true);
        if (hasContents)
        {
            var error = await Assert.ThrowsAsync<IOException>(() => adapter.DeleteEntryAsync(entry, default));
            Assert.Contains("must be empty", error.Message);
            Assert.Empty(fixture.Deleted);
        }
        else
        {
            await adapter.DeleteEntryAsync(entry, default);
            Assert.Equal([child], fixture.Deleted);
        }
    }

    [Fact]
    public async Task FocasFolderChangesRejectSystemPathsWildcardsAndWriteProtectedFolders()
    {
        var adapter = new FocasProgramTransfer(FanucProfile(), () => throw new InvalidOperationException("The SDK should not open."));
        const string parent = "//CNC_MEM/USER/PATH1/";
        await Assert.ThrowsAsync<ArgumentException>(() => adapter.CreateFolderAsync("//CNC_MEM/USER/", "New jobs", default));
        await Assert.ThrowsAsync<ArgumentException>(() => adapter.CreateFolderAsync(parent, "../OTHER", default));
        await Assert.ThrowsAsync<ArgumentException>(async () => await adapter.DeleteEntryAsync(new FocasDirectoryEntry("PATH1", parent, true, null, "", true), default));
        await Assert.ThrowsAsync<ArgumentException>(async () => await adapter.DeleteEntryAsync(new FocasDirectoryEntry("J*", parent + "J*/", true, null, "", true), default));
        await Assert.ThrowsAsync<ArgumentException>(async () => await adapter.DeleteEntryAsync(new FocasDirectoryEntry("LOCKED", parent + "LOCKED/", true, null, "", true)
        { IsWriteProtected = true }, default));
    }

    [Theory]
    [InlineData(@"PLC:\", "O1001.H")]
    [InlineData(@"TNC:\jobs\..\", "O1001.H")]
    [InlineData(@"TNC:\jobs", "../O1001.H")]
    [InlineData(@"TNC:\jobs", "TNC.SYS")]
    public void Lsv2RejectsEverythingOutsideTncProgramFiles(string path, string file)
    {
        Assert.Throws<ArgumentException>(() => Lsv2ProgramTransfer.ProgramPath(path, file));
        Assert.Equal(@"TNC:\jobs\O1001.H", Lsv2ProgramTransfer.ProgramPath(@"TNC:\jobs", "O1001.H"));
    }

    [Fact]
    public void Lsv2ListsSubfoldersAndDistinguishesReadablePrograms()
    {
        var entries = Lsv2ProgramTransfer.ParseDirectory(@"TNC:\JOBS", """
            [
                {"Name":"tool.t","Size":500},
                {"Name":"Setup (A)","IsDirectory":true},
                {"Name":"MILL.H","Size":120},
                {"Name":"LOCKED.I","IsProtected":true,"Size":130},
                {"Name":"..","IsDirectory":true},
                {"Name":"..\\ESCAPE","IsDirectory":true}
            ]
            """);
        Assert.Equal(5, entries.Count);
        var folder = Assert.Single(entries, entry => entry.Name == "Setup (A)");
        Assert.True(folder.IsDirectory && folder.CanOpen);
        Assert.True(folder.CanDelete);
        Assert.Equal(@"TNC:\JOBS\Setup (A)", folder.FullPath);
        var program = Assert.Single(entries, entry => !entry.IsDirectory && entry.CanOpen);
        Assert.Equal(@"TNC:\JOBS\MILL.H", program.FullPath);
        Assert.Equal(120, program.Size);
        Assert.True(program.CanDelete);
        Assert.False(Assert.Single(entries, entry => entry.Name == "LOCKED.I").CanDelete);
        Assert.False(Assert.Single(entries, entry => entry.Name == "tool.t").CanDelete);
        Assert.False(Assert.Single(entries, entry => entry.Name == @"..\ESCAPE").CanOpen);
    }

    [Theory]
    [InlineData(@"TNC:\JOBS", @"..\OTHER")]
    [InlineData(@"TNC:\JOBS", "*")]
    [InlineData(@"TNC:\JOBS", " ")]
    [InlineData(@"PLC:\", "SHOP")]
    public async Task Lsv2CreationRejectsNonChildNamesAndOtherDrives(string parent, string name)
    {
        var adapter = new Lsv2ProgramTransfer(new MachineProfile(), null);
        await Assert.ThrowsAsync<ArgumentException>(() => adapter.CreateFolderAsync(parent, name, default));
    }

    [Theory]
    [InlineData(@"TNC:\JOBS\Setup (A)", @"TNC:\JOBS")]
    [InlineData(@"TNC:\JOBS", @"TNC:\")]
    [InlineData(@"TNC:\", null)]
    public void Lsv2BrowserNavigatesUpToTncRoot(string directory, string? expected)
    {
        var adapter = new Lsv2ProgramTransfer(new MachineProfile(), null);
        Assert.Equal(expected, adapter.ParentFolder(directory));
    }

    [Fact]
    public async Task Lsv2TextExportAllowsProgramTextAndRejectsBinaryControlBytes()
    {
        string file = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(file, Encoding.Latin1.GetBytes("0 BEGIN PGM SAMPLE MM\r\n1 ; Café\r\n2 END PGM SAMPLE MM\r\n"));
            await Lsv2ProgramTransfer.ValidateTextExportAsync(file, default);
            await File.WriteAllBytesAsync(file, [0x10, 0, 0, 0, 0x45, 0x4e, 0x44]);
            var error = await Assert.ThrowsAsync<IOException>(() => Lsv2ProgramTransfer.ValidateTextExportAsync(file, default));
            Assert.Contains("binary data", error.Message);
        }
        finally { File.Delete(file); }
    }

    private static MachineProfile FanucProfile() => new() { Connection = ConnectionKind.FanucFocas, Host = "127.0.0.1", Port = 8193 };

    private sealed class FocasFixture : IFocasProgramSession, IFocasProgramFolderSession
    {
        public List<byte> Written { get; } = [];
        public byte[] Returned { get; init; } = [];
        public short WriteCompletionCode { get; init; }
        public short? ErrorDetail { get; init; }
        public short? ReadErrorDetail() => ErrorDetail;
        public short DeleteStatus { get; init; }
        public List<string> Deleted { get; } = [];
        public List<string> Created { get; } = [];
        public short DeleteEntry(string path) { Deleted.Add(path); return DeleteStatus; }
        public short CreateFolder(string path) { Created.Add(path); return 0; }
        public short ReadCompletionCode { get; init; }
        public bool Closed { get; private set; }
        public int StallCount { get; private set; }
        public FocasFolderItem[] Entries { get; init; } = [];
        public Dictionary<string, FocasFolderItem[]>? FolderContents { get; init; }
        public List<int> DirectoryOffsets { get; } = [];
        public string? ReadPath { get; private set; }
        public string? WritePath { get; private set; }
        public bool ReadFinished { get; private set; }
        private int readOffset;

        public short StartWrite() => 0;
        public short Write(ref int count, byte[] bytes)
        {
            if (StallCount == 0) { StallCount++; return 10; }
            count = Math.Min(count, 4);
            Written.AddRange(bytes.AsSpan(0, count).ToArray());
            return 0;
        }
        public short EndWrite() => WriteCompletionCode;
        public short StartRead(int programNumber) => 0;
        public short Read(ref int count, byte[] bytes)
        {
            count = Math.Min(Math.Min(count, 5), Returned.Length - readOffset);
            if (count == 0) return -2;
            Returned.AsSpan(readOffset, count).CopyTo(bytes);
            readOffset += count;
            return 0;
        }
        public short EndRead() { ReadFinished = true; return ReadCompletionCode; }
        private FocasFolderItem[] Items(string folder) => FolderContents == null ? Entries : FolderContents.GetValueOrDefault(folder) ?? [];
        public short CountDirectory(string folder, out int total) { total = Items(folder).Length; return 0; }
        public short ReadDirectory(string folder, short offset, short capacity, out FocasFolderItem[] page)
        {
            DirectoryOffsets.Add(offset);
            page = Items(folder).Skip(offset).Take(capacity).ToArray();
            return 0;
        }
        public short StartFolderRead(string path) { ReadPath = path; return 0; }
        public short ReadFolderProgram(ref int count, byte[] bytes) => Read(ref count, bytes);
        public short EndFolderRead() => EndRead();
        public short StartFolderWrite(string path) { WritePath = path; return 0; }
        public short WriteFolderProgram(ref int count, byte[] bytes) => Write(ref count, bytes);
        public short EndFolderWrite() => EndWrite();
        public void Dispose() => Closed = true;
    }
}
