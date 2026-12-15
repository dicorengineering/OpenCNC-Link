using System.Buffers.Binary;
using System.Text;

namespace OpenCnc.Core;

internal static class GZeroLatheFiles
{
    private const int RecordSize = 128;
    private const int VersionOffset = 123;
    internal static string? ReadSourcePreview(long length, ReadOnlySpan<byte> bytes)
    {
        if (length % RecordSize != 0 || bytes.Length < RecordSize
            || BinaryPrimitives.ReadUInt16LittleEndian(bytes) != 1)
            return null;

        var preview = new StringBuilder();
        int count = bytes.Length / RecordSize;
        for (int index = 0; index < count; index++)
        {
            var record = bytes.Slice(index * RecordSize, RecordSize);
            if (!HasRecognizedVersion(record[VersionOffset..])) return null;

            // The source text follows the record number and command byte and ends with an underscore.
            var field = record[3..VersionOffset].TrimEnd((byte)' ');
            if (field.IsEmpty || field[^1] != '_') return null;
            foreach (byte value in field)
            {
                if (value is < 32 or > 126) return null;
            }

            if (index == count - 1 && bytes.Length == length && index > 0
                && record.SequenceEqual(bytes.Slice((index - 1) * RecordSize, RecordSize)))
                continue;
            if (preview.Length > 0) preview.Append("\r\n");
            preview.Append(Encoding.ASCII.GetString(field[..^1]).Trim());
        }
        return preview.ToString();
    }

    internal static int? FindPostedProgramOffset(string preview)
    {
        if (!preview.AsSpan().TrimStart().StartsWith("[", StringComparison.Ordinal))
            return null;

        bool hasSetupReport = false;
        int? programStart = null;
        for (int offset = 0; offset < preview.Length;)
        {
            var line = preview.AsSpan(offset);
            int ending = line.IndexOfAny('\r', '\n');
            if (ending < 0) ending = line.Length;
            line = line[..ending].Trim();
            if (line.StartsWith("[", StringComparison.Ordinal))
            {
                programStart = null;
                hasSetupReport |= line[1..].TrimStart().StartsWith("TOOL ", StringComparison.OrdinalIgnoreCase)
                    || line.EndsWith(".p", StringComparison.OrdinalIgnoreCase);
            }
            else if (hasSetupReport)
            {
                if (line.SequenceEqual("%") || line.StartsWith("(", StringComparison.Ordinal))
                    programStart ??= offset;
                else if (line.Length >= 2 && char.ToUpperInvariant(line[0]) is 'O' or 'N' or 'G' or 'M'
                    && char.IsAsciiDigit(line[1]))
                    return programStart ?? offset;
                else if (!line.IsEmpty)
                    programStart = null;
            }

            offset += ending;
            if (offset < preview.Length && preview[offset] == '\r') offset++;
            if (offset < preview.Length && preview[offset] == '\n') offset++;
        }
        return hasSetupReport ? -1 : null;
    }

    private static bool HasRecognizedVersion(ReadOnlySpan<byte> version) =>
        version.Length == 5 && IsDigit(version[0]) && version[1] == '.' && IsDigit(version[2])
        && (IsDigit(version[3]) || version[3] == ' ') && version[4] is >= 32 and <= 126;

    private static bool IsDigit(byte value) => value is >= (byte)'0' and <= (byte)'9';
}
