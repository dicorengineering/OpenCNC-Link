using System.Text;

namespace OpenCnc.Core;

public sealed record ProgramLineStart(long Offset, string Preview)
{
    public static async Task<ProgramLineStart> FindAsync(Stream snapshot, long line, string encodingName, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(line, 1);
        var encoding = Encoding.GetEncoding(encodingName);
        if (!encoding.GetBytes("\r\n").AsSpan().SequenceEqual("\r\n"u8))
            throw new InvalidDataException("Starting at a line requires an encoding with single-byte CR and LF, such as ASCII or UTF-8.");

        var buffer = new byte[8192];
        long currentLine = 1;
        bool previousCr = false;
        snapshot.Position = 0;
        int count;
        while ((count = await snapshot.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            long chunkStart = snapshot.Position - count;
            for (int index = 0; index < count; index++)
            {
                byte value = buffer[index];
                bool trailingLf = previousCr && value == '\n';
                if (currentLine == line && !trailingLf)
                {
                    long offset = chunkStart + index;
                    string preview = await ReadPreviewAsync(snapshot, offset, encoding, token).ConfigureAwait(false);
                    snapshot.Position = offset;
                    return new(offset, preview);
                }
                if (value == '\r' || (value == '\n' && !trailingLf)) currentLine++;
                previousCr = value == '\r';
            }
        }
        throw new InvalidDataException($"Transfer line {line:N0} has no bytes to send. Choose a line in the transfer copy.");
    }

    private static async Task<string> ReadPreviewAsync(Stream snapshot, long offset, Encoding encoding, CancellationToken token)
    {
        snapshot.Position = offset;
        var preview = new byte[(int)Math.Min(161, snapshot.Length - offset)];
        await snapshot.ReadExactlyAsync(preview, token).ConfigureAwait(false);
        int end = Array.FindIndex(preview, value => value is (byte)'\r' or (byte)'\n');
        int length = end >= 0 ? end : Math.Min(160, preview.Length);
        if (length == 0) return "(blank line)";
        string text = encoding.GetString(preview, 0, length);
        return end < 0 && preview.Length > length ? text + "…" : text;
    }
}
