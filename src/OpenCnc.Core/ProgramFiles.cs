using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenCnc.Core;

public record ProgramInspection(long Length, string Sha256, string? ProgramNumber, string Preview, IReadOnlyList<string> Warnings);
public static class ProgramFiles
{
    public static async Task<ProgramInspection> InspectAsync(string path, MachineProfile profile, CancellationToken token = default)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[8192]; var preview = new MemoryStream();
        long length = 0; bool invalid = false, flowBytes = false;
        int count;
        while ((count = await input.ReadAsync(buffer, token)) > 0)
        {
            hash.AppendData(buffer, 0, count); length += count;
            if (preview.Length < 32768) preview.Write(buffer, 0, Math.Min(count, 32768 - (int)preview.Length));
            for (int i = 0; i < count; i++)
            {
                invalid |= buffer[i] >= (1 << profile.Serial.DataBits);
                flowBytes |= buffer[i] is 0x11 or 0x13;
            }
        }
        if (length == 0) throw new InvalidDataException("The selected program is empty.");
        bool rawSerial = profile.Connection is ConnectionKind.WaveshareTcp or ConnectionKind.Serial;
        if (rawSerial && invalid) throw new InvalidDataException("Program contains bytes that cannot be preserved with the selected serial data bits. Select the correct framing or explicitly transform the encoding.");
        if (rawSerial && profile.Serial.FlowControl == SerialFlow.XonXoff && flowBytes) throw new InvalidDataException("Program contains XON/XOFF control bytes; choose a compatible protocol before sending.");
        string text = Encoding.ASCII.GetString(preview.ToArray());
        var number = Regex.Match(text, @"(?m)^\s*O\d{1,8}\b");
        List<string> warnings = [];
        if (!number.Success) warnings.Add("No O-number found in the first 32 KiB; confirm control-specific naming.");
        if (!text.TrimStart().StartsWith('%')) warnings.Add("No leading % delimiter detected; verify the control's requirements.");
        warnings.Add("Syntax inspection cannot establish machining safety or control compatibility.");
        return new(length, Convert.ToHexString(hash.GetHashAndReset()), number.Success ? number.Value.Trim() : null, text, warnings);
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
            while ((count = await reader.ReadAsync(chars.AsMemory(), token)) > 0)
                for (int i = 0; i < count; i++) if (!char.IsWhiteSpace(chars[i])) { first ??= chars[i]; last = chars[i]; }
            input.Position = 0; reader.DiscardBufferedData();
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
