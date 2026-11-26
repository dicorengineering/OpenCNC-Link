using System.Security.Cryptography;
using System.Text;

namespace OpenCnc.Core;

/// <summary>Holds a verified, bounded editing view. The source file is never written.</summary>
public sealed class ProgramDocument
{
    public const int MaxEditableBytes = 2 * 1024 * 1024;
    private readonly Encoding? encoding;
    private readonly string lineEnding;

    private ProgramDocument(string path, ProgramInspection inspection, string text, Encoding? encoding, string lineEnding, string? readOnlyReason)
    {
        Path = path;
        Inspection = inspection;
        Text = text;
        this.encoding = encoding;
        this.lineEnding = lineEnding;
        ReadOnlyReason = readOnlyReason;
    }

    public string Path { get; }
    public ProgramInspection Inspection { get; }
    public string Text { get; }
    public string? ReadOnlyReason { get; }

    public static async Task<ProgramDocument> OpenAsync(string path, MachineProfile profile, CancellationToken token = default)
    {
        var inspection = await ProgramFiles.InspectAsync(path, profile, token);
        if (inspection.Length > MaxEditableBytes)
            return ReadOnly("Preview shows the first 32 KiB. Programs over 2 MiB open read-only.");

        var bytes = new byte[(int)inspection.Length];
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        await input.ReadExactlyAsync(bytes, token);
        if (input.ReadByte() != -1 || Convert.ToHexString(SHA256.HashData(bytes)) != inspection.Sha256)
            throw new IOException("The program changed while opening. Open it again.");

        try
        {
            var codec = Encoding.GetEncoding(profile.Program.EncodingName, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            string original = codec.GetString(bytes);
            if (ContainsNonEditingCharacters(original) || !codec.GetBytes(original).AsSpan().SequenceEqual(bytes))
                return ReadOnly("This file cannot be edited without changing its character encoding.");
            string ending = FindLineEnding(original);
            if (ending.Length == 0)
                return new ProgramDocument(path, inspection, original, null, "\r\n", "Files with mixed line endings open read-only.");
            return new ProgramDocument(path, inspection, NormalizeNewlines(original), codec, ending, null);
        }
        catch (ArgumentException)
        {
            return ReadOnly("This file does not match the selected program encoding. It opens read-only.");
        }

        ProgramDocument ReadOnly(string reason) => new(path, inspection, NormalizeNewlines(inspection.Preview), null, "\r\n", reason);
    }

    public byte[]? EncodeEdits(string text)
    {
        if (encoding == null) return null;
        string normalized = NormalizeNewlines(text);
        if (normalized == Text) return null;
        if (string.IsNullOrWhiteSpace(normalized)) throw new InvalidDataException("The edited program is empty.");
        if (ContainsNonEditingCharacters(normalized)) throw new InvalidDataException("The edited program contains unsupported control characters.");
        string restored = normalized.Replace("\r\n", lineEnding);
        try
        {
            if (encoding.GetByteCount(restored) > MaxEditableBytes)
                throw new InvalidDataException("The edited program is over the 2 MiB editing limit.");
            return encoding.GetBytes(restored);
        }
        catch (EncoderFallbackException ex) { throw new InvalidDataException("The edits use characters outside the selected program encoding.", ex); }
    }

    public bool HasEdits(string text) => encoding != null && NormalizeNewlines(text) != Text;

    public async Task PrepareTransferAsync(string destination, string text, ProgramOptions options, CancellationToken token = default)
    {
        var edited = EncodeEdits(text);
        await using Stream input = edited == null
            ? new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true)
            : new MemoryStream(edited, writable: false);
        if (edited == null)
        {
            var hash = await SHA256.HashDataAsync(input, token);
            if (Convert.ToHexString(hash) != Inspection.Sha256) throw new IOException("The source program changed. Open it again before sending.");
            input.Position = 0;
        }
        await ProgramFiles.PrepareAsync(input, destination, options, token);
    }

    private static string NormalizeNewlines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");

    private static bool ContainsNonEditingCharacters(string text) => text.Any(c => c == '\ufeff' || (char.IsControl(c) && c is not ('\r' or '\n' or '\t')));

    private static string FindLineEnding(string text)
    {
        string? ending = null;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\n' or '\r')) continue;
            string next = text[i] == '\n' ? "\n" : "\r";
            if (next == "\r" && i + 1 < text.Length && text[i + 1] == '\n') { next = "\r\n"; i++; }
            if (ending != null && ending != next) return "";
            ending = next;
        }
        return ending ?? "\r\n";
    }
}
