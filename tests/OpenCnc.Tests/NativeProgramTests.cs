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
            var session = new FocasFixture { WriteCompletionCode = 5 };
            var adapter = new FocasProgramTransfer(FanucProfile(), () => session);
            var error = await Assert.ThrowsAsync<IOException>(() => adapter.UploadAsync(path, "O1001.nc", default));
            Assert.Contains("finalize", error.Message);
            Assert.Equal(data, session.Written);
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

    [Fact]
    public async Task FocasFolderUploadSendsTheConfirmedFolderAndExactBytes()
    {
        var path = Path.GetTempFileName();
        try
        {
            const string folder = "//CNC_MEM/USER/PATH2/";
            var bytes = "%\nO1001\nM30\n%\n"u8.ToArray();
            await File.WriteAllBytesAsync(path, bytes);
            var session = new FocasFixture();
            var adapter = new FocasProgramTransfer(FanucProfile(), () => session);
            await adapter.UploadToMemoryFolderAsync(path, folder, default, () => Assert.Null(session.WritePath));
            Assert.Equal(folder, session.WritePath);
            Assert.Equal(bytes, session.Written);
            Assert.True(session.Closed);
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
    [InlineData(@"PLC:\", "O1001.H")]
    [InlineData(@"TNC:\jobs\..\", "O1001.H")]
    [InlineData(@"TNC:\jobs", "../O1001.H")]
    [InlineData(@"TNC:\jobs", "TNC.SYS")]
    public void Lsv2RejectsEverythingOutsideTncProgramFiles(string path, string file)
    {
        Assert.Throws<ArgumentException>(() => Lsv2ProgramTransfer.ProgramPath(path, file));
        Assert.Equal(@"TNC:\jobs\O1001.H", Lsv2ProgramTransfer.ProgramPath(@"TNC:\jobs", "O1001.H"));
    }

    private static MachineProfile FanucProfile() => new() { Connection = ConnectionKind.FanucFocas, Host = "127.0.0.1", Port = 8193 };

    private sealed class FocasFixture : IFocasProgramSession, IFocasProgramFolderSession
    {
        public List<byte> Written { get; } = [];
        public byte[] Returned { get; init; } = [];
        public short WriteCompletionCode { get; init; }
        public short ReadCompletionCode { get; init; }
        public bool Closed { get; private set; }
        public int StallCount { get; private set; }
        public FocasFolderItem[] Entries { get; init; } = [];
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
        public short CountDirectory(string folder, out int total) { total = Entries.Length; return 0; }
        public short ReadDirectory(string folder, short offset, short capacity, out FocasFolderItem[] page)
        {
            DirectoryOffsets.Add(offset);
            page = Entries.Skip(offset).Take(capacity).ToArray();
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
