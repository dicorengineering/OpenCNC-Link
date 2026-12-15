using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenCnc.Core;

public record ProgramInspection(long Length, string Sha256, string? ProgramNumber, string Preview, IReadOnlyList<string> Warnings)
{
    internal byte HighestByte { get; init; }
    internal bool ContainsFlowBytes { get; init; }
    internal bool ContainsControlBytes { get; init; }
    internal string? GZeroSourcePreview { get; init; }
    public string? ProgramName { get; init; }

    public string? GetSerialTransferIssue(MachineProfile profile)
    {
        if (!profile.UsesSerialFraming) return null;
        bool exceedsDataBits = HighestByte >= (1 << profile.Serial.DataBits);
        bool conflictsWithFlow = ContainsFlowBytes && profile.Serial.FlowControl == SerialFlow.XonXoff;
        return (exceedsDataBits, conflictsWithFlow) switch
        {
            (true, true) => $"The file contains bytes outside {profile.Serial.DataBits}-bit serial framing and includes XON/XOFF control bytes.",
            (true, false) => $"The file contains bytes outside {profile.Serial.DataBits}-bit serial framing.",
            (false, true) => "The file contains XON/XOFF control bytes that conflict with this machine's flow control.",
            _ => null
        };
    }
}

public static class ProgramFiles
{
    public static async Task<ProgramInspection> InspectAsync(string path, MachineProfile profile, CancellationToken token = default)
    {
        var inspection = await InspectSourceAsync(path, profile, token);
        if (inspection.GetSerialTransferIssue(profile) is { } issue) throw new InvalidDataException(issue);
        return inspection;
    }

    internal static async Task<ProgramInspection> InspectSourceAsync(string path, MachineProfile profile, CancellationToken token)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[8192]; var preview = new MemoryStream();
        long length = 0;
        byte highestByte = 0;
        bool flowBytes = false, controlBytes = false;
        int count;
        while ((count = await input.ReadAsync(buffer, token)) > 0)
        {
            hash.AppendData(buffer, 0, count); length += count;
            if (preview.Length < 32768) preview.Write(buffer, 0, Math.Min(count, 32768 - (int)preview.Length));
            for (int i = 0; i < count; i++)
            {
                byte value = buffer[i];
                highestByte = Math.Max(highestByte, value);
                flowBytes |= value is 0x11 or 0x13;
                controlBytes |= value == 127 || value < 32 && value is not (9 or 10 or 13);
            }
        }
        if (length == 0) throw new InvalidDataException("The selected program is empty.");
        var sample = preview.ToArray();
        string text = Encoding.ASCII.GetString(sample);
        string? number = null;
        string? name = null;
        if (profile.Connection == ConnectionKind.FanucFocas)
        {
            ReadOnlySpan<byte> utf8Marker = [0xEF, 0xBB, 0xBF];
            string previewText = sample.AsSpan().StartsWith(utf8Marker) ? text[utf8Marker.Length..] : text;
            var headers = FanucProgramHeader.FindAll(previewText);
            if (headers.Count > 0)
            {
                var header = headers[0];
                if (header.Groups["number"].Success) number = "O" + header.Groups["number"].Value;
                else name = header.Groups["name"].Value;
            }
        }
        else
        {
            var header = Regex.Match(text, @"(?m)^\s*O\d{1,8}\b");
            if (header.Success) number = header.Value.Trim();
        }
        List<string> warnings = [];
        if (number == null && name == null && profile.Connection == ConnectionKind.FanucFocas)
            warnings.Add("No FANUC O-number or <program name> found in the first 32 KiB.");
        if (profile.Connection != ConnectionKind.FanucFocas && !text.TrimStart().StartsWith('%'))
            warnings.Add("No leading % delimiter detected; verify the control's requirements.");
        warnings.Add("Syntax inspection cannot establish machining safety or control compatibility.");
        return new(length, Convert.ToHexString(hash.GetHashAndReset()), number, text, warnings)
        {
            ProgramName = name,
            HighestByte = highestByte,
            ContainsFlowBytes = flowBytes,
            ContainsControlBytes = controlBytes,
            GZeroSourcePreview = GZeroLatheFiles.ReadSourcePreview(length, sample)
        };
    }

    /// <summary>Only explicitly selected transformations alter output. Always writes a separate snapshot.</summary>
    public static async Task PrepareAsync(string source, string destination, ProgramOptions options, CancellationToken token = default)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        await PrepareAsync(input, destination, options, token);
    }

    public static async Task PrepareAsync(Stream input, string destination, ProgramOptions options, CancellationToken token = default)
    {
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true);
        if (!options.TransformEnabled) { await input.CopyToAsync(output, token); return; }
        var encoding = Encoding.GetEncoding(options.EncodingName, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        using var reader = new StreamReader(input, encoding, false, 8192, true);
        using var writer = new StreamWriter(output, encoding, 8192, true);
        var ending = options.LineEnding switch { LineEnding.Cr => "\r", LineEnding.Lf => "\n", _ => "\r\n" };
        char? first = null, last = null;
        var chars = new char[8192]; int count;
        if (options.AddPercentDelimiters)
        {
            long start = input.Position;
            while ((count = await reader.ReadAsync(chars.AsMemory(), token)) > 0)
                for (int i = 0; i < count; i++) if (!char.IsWhiteSpace(chars[i])) { first ??= chars[i]; last = chars[i]; }
            input.Position = start; reader.DiscardBufferedData();
        }
        await writer.WriteAsync(options.Prefix.AsMemory(), token);
        if (options.AddPercentDelimiters && first != '%') await writer.WriteAsync(("%" + ending).AsMemory(), token);
        bool priorCr = false;
        while ((count = await reader.ReadAsync(chars.AsMemory(), token)) > 0)
        {
            if (options.LineEnding == LineEnding.Original) { await writer.WriteAsync(chars.AsMemory(0, count), token); continue; }
            var transformed = new StringBuilder(count * 2);
            for (int i = 0; i < count; i++)
            {
                char c = chars[i];
                if (c == '\r') transformed.Append(ending);
                else if (c == '\n') { if (!priorCr) transformed.Append(ending); }
                else transformed.Append(c);
                priorCr = c == '\r';
            }
            await writer.WriteAsync(transformed.ToString().AsMemory(), token);
        }
        if (options.AddPercentDelimiters && last != '%') await writer.WriteAsync((ending + "%" + ending).AsMemory(), token);
        await writer.WriteAsync(options.Suffix.AsMemory(), token);
        await writer.FlushAsync(token);
    }
}
