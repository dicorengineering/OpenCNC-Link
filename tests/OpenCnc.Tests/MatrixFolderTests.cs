using OpenCnc.Core;
using OpenCnc.Infrastructure;

namespace OpenCnc.Tests;

public class MatrixFolderTests
{
    [Fact]
    public async Task MatrixFolderPublishesNewProgramsAndSavesTheSameBytes()
    {
        using var fixture = new MatrixFixture();
        var browser = (INativeProgramBrowser)NativeProgramTransfer.Create(fixture.Profile);
        var programs = new MatrixFolderTransfer(fixture.Profile);
        await browser.ProbeAsync(default);
        Assert.Equal(fixture.Folder, browser.InitialFolder);
        Assert.Equal(fixture.Folder, browser.ParentFolder(fixture.Jobs));
        Assert.Null(browser.ParentFolder(fixture.Folder));

        byte[] program = "%\r\nO1001\r\n(MATRIX COPY TEST)\r\n%\r\n"u8.ToArray();
        await File.WriteAllBytesAsync(fixture.Source, program);
        await programs.UploadToFolderAsync(fixture.Source, "O1001.EIA", fixture.Jobs, default);
        string published = Path.Combine(fixture.Jobs, "O1001.EIA");
        Assert.Equal(program, await File.ReadAllBytesAsync(published));

        await File.WriteAllTextAsync(fixture.Source, "another draft");
        await Assert.ThrowsAsync<IOException>(() => programs.UploadToFolderAsync(fixture.Source, "O1001.EIA", fixture.Jobs, default));
        await File.WriteAllTextAsync(Path.Combine(fixture.Jobs, "unrelated.txt"), "not a configured extension");
        var entry = Assert.Single(await browser.ListDirectoryAsync(fixture.Jobs, default));
        Assert.Equal("O1001.EIA", entry.Name);
        Assert.Contains("MATRIX COPY TEST", (await browser.PreviewAsync(entry, default)).Text);
        await browser.DownloadEntryAsync(entry, fixture.Download, default);
        Assert.Equal(program, await File.ReadAllBytesAsync(fixture.Download));
        Assert.Equal(program, await File.ReadAllBytesAsync(published));
    }

    [Fact]
    public async Task MatrixFolderRejectsPathsOutsideTheShareAndWrongExtensions()
    {
        using var fixture = new MatrixFixture();
        var browser = new MatrixFolderTransfer(fixture.Profile);
        await File.WriteAllTextAsync(fixture.Source, "test");
        await Assert.ThrowsAsync<ArgumentException>(() => browser.ListDirectoryAsync(Path.GetDirectoryName(fixture.Folder)!, default));
        await Assert.ThrowsAsync<ArgumentException>(() => browser.UploadAsync(fixture.Source, "../O1001.EIA", default));
        await Assert.ThrowsAsync<ArgumentException>(() => browser.UploadAsync(fixture.Source, "O1001.TXT", default));
        Assert.Empty(Directory.GetFiles(fixture.Folder));
    }

    private sealed class MatrixFixture : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("opencnc-matrix-").FullName;
        public string Folder { get; }
        public string Jobs { get; }
        public string Source => Path.Combine(root, "source.tmp");
        public string Download => Path.Combine(root, "download.EIA");
        public MachineProfile Profile { get; }

        public MatrixFixture()
        {
            Folder = Directory.CreateDirectory(Path.Combine(root, "HD IO")).FullName;
            Jobs = Directory.CreateDirectory(Path.Combine(Folder, "Jobs")).FullName;
            Profile = new MachineProfile
            {
                Name = "Matrix fixture",
                Connection = ConnectionKind.MazakMatrixFolder,
                Host = "",
                MatrixIoFolder = Folder,
                ProgramExtensions = ".eia,.nc"
            };
            Profile.Validate();
        }

        public void Dispose() => Directory.Delete(root, recursive: true);
    }
}
