using System.Text;
using OpenCnc.Core;

namespace OpenCnc.Tests;

public class ProgramLineStartTests
{
    [Theory]
    [InlineData("one\r\ntwo\r\nthree", 3, 10, "three")]
    [InlineData("one\rtwo\rthree", 2, 4, "two")]
    [InlineData("one\ntwo\nthree", 2, 4, "two")]
    [InlineData("one\r\ntwo\nthree\r\nfour", 3, 9, "three")]
    [InlineData("one\r\n\r\nthree", 2, 5, "(blank line)")]
    public async Task ReturnsTheFirstByteOfTheRequestedPhysicalLine(string program, int line, int offset, string preview)
    {
        using var snapshot = new MemoryStream(Encoding.ASCII.GetBytes(program));
        var start = await ProgramLineStart.FindAsync(snapshot, line, "us-ascii");
        Assert.Equal(offset, start.Offset);
        Assert.Equal(preview, start.Preview);
        Assert.Equal(offset, snapshot.Position);
    }

    [Fact]
    public async Task CrLfThatStraddlesTheReadBufferCountsAsOneLineEnding()
    {
        string program = new string('A', 8191) + "\r\nN200\r\n";
        using var snapshot = new MemoryStream(Encoding.ASCII.GetBytes(program));
        var start = await ProgramLineStart.FindAsync(snapshot, 2, "us-ascii");
        Assert.Equal(8193, start.Offset);
        Assert.Equal("N200", start.Preview);
        await Assert.ThrowsAsync<InvalidDataException>(() => ProgramLineStart.FindAsync(snapshot, 3, "us-ascii"));
    }

    [Fact]
    public async Task RefusesLineCountingWithMultiByteControlCharacters()
    {
        using var snapshot = new MemoryStream(Encoding.Unicode.GetBytes("one\r\ntwo"));
        await Assert.ThrowsAsync<InvalidDataException>(() => ProgramLineStart.FindAsync(snapshot, 2, "utf-16"));
    }
}
