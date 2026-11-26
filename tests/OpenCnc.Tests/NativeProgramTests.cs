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

    private sealed class FocasFixture : IFocasProgramSession
    {
        public List<byte> Written { get; } = [];
        public byte[] Returned { get; init; } = [];
        public short WriteCompletionCode { get; init; }
        public bool Closed { get; private set; }
        public int StallCount { get; private set; }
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
        public short EndRead() => 0;
        public void Dispose() => Closed = true;
    }
}
