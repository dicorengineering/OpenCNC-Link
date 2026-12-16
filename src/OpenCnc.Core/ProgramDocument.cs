using System.Security.Cryptography;
using System.Text;

namespace OpenCnc.Core;

/// <summary>Holds a verified, bounded editing view. Only SaveEditsAsync replaces the source.</summary>
public sealed class ProgramDocument
{
    public const int MaxEditableBytes = 2 * 1024 * 1024;
    private readonly Encoding? encoding;
    private readonly string lineEnding;
    private readonly int sourceOffset;

    private ProgramDocument(string path, ProgramInspection inspection, string text, Encoding? encoding, string lineEnding,
        string? readOnlyReason, bool isBinary = false, int sourceOffset = 0)
    {
        Path = path;
        Inspection = inspection;
        Text = text;
        this.encoding = encoding;
        this.lineEnding = lineEnding;
        ReadOnlyReason = readOnlyReason;
        IsBinary = isBinary;
        this.sourceOffset = sourceOffset;
    }

    public string Path { get; }
    public ProgramInspection Inspection { get; }
    public string Text { get; }
    public string? ReadOnlyReason { get; }
    public bool IsBinary { get; }
    public bool IsGZeroLatheSource => Inspection.GZeroSourcePreview != null;
    public bool HasGZeroSetupReport => sourceOffset > 0;
    private string? SourceTransferIssue => IsGZeroLatheSource
        ? "Post this G-ZERO Lathe source with the machine’s post processor, then open the generated .T file."
        : sourceOffset < 0 ? "No program blocks found after the G-ZERO setup report in the first 32 KiB. Open a complete posted program."
        : HasGZeroSetupReport && IsBinary ? "The posted G-ZERO program contains binary data. Open a plain-text post for this machine."
        : null;

    public string? GetTransferIssue(MachineProfile profile)
    {
        if (SourceTransferIssue != null) return SourceTransferIssue;
        if (!HasGZeroSetupReport && Inspection.GetSerialTransferIssue(profile) is { } issue)
            return issue + " Open a plain-text NC export for this machine.";
        return null;
    }

    public static Task<ProgramDocument> OpenAsync(string path, MachineProfile profile, CancellationToken token = default) =>
        ReadAsync(path, path, profile, token);

    private static async Task<ProgramDocument> ReadAsync(string path, string inputPath, MachineProfile profile, CancellationToken token)
    {
        var inspection = await ProgramFiles.InspectSourceAsync(inputPath, profile, token);
        if (inspection.GZeroSourcePreview is { } source)
        {
            string status = inspection.Length > 32768 ? "G-ZERO Lathe source preview shows the first 256 records." : "G-ZERO Lathe source preview.";
            return new(path, inspection, source, null, "\r\n", status, isBinary: true);
        }
        int offset = System.IO.Path.GetExtension(path).Equals(".t", StringComparison.OrdinalIgnoreCase)
            ? GZeroLatheFiles.FindPostedProgramOffset(inspection.Preview) ?? 0
            : 0;
        if (offset < 0) return ReadOnly("Incomplete G-ZERO post.");
        if (inspection.Length > MaxEditableBytes)
            return offset == 0 && inspection.ContainsControlBytes
                ? Binary()
                : ReadOnly("Preview shows the first 32 KiB. Programs over 2 MiB open read-only.");

        var bytes = new byte[(int)inspection.Length];
        await using var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        await input.ReadExactlyAsync(bytes, token);
        if (input.ReadByte() != -1 || Convert.ToHexString(SHA256.HashData(bytes)) != inspection.Sha256)
            throw new IOException("The program changed while opening. Open it again.");

        try
        {
            var codec = Encoding.GetEncoding(profile.Program.EncodingName, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            var program = bytes.AsSpan(offset);
            string original = codec.GetString(program);
            if (original.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                return Binary();
            if (ContainsNonEditingCharacters(original) || !codec.GetBytes(original).AsSpan().SequenceEqual(program))
                return ReadOnly("This file cannot be edited without changing its character encoding.");
            string ending = FindLineEnding(original);
            if (ending.Length == 0)
                return new ProgramDocument(path, inspection, original, null, "\r\n", "Files with mixed line endings open read-only.", sourceOffset: offset);
            return new ProgramDocument(path, inspection, NormalizeNewlines(original), codec, ending, null, sourceOffset: offset);
        }
        catch (ArgumentException)
        {
            return inspection.ContainsControlBytes ? Binary() : ReadOnly("This file does not match the selected program encoding. It opens read-only.");
        }

        ProgramDocument ReadOnly(string reason) =>
            new(path, inspection, NormalizeNewlines(inspection.Preview[Math.Max(0, offset)..]), null, "\r\n", reason, sourceOffset: offset);
        ProgramDocument Binary() =>
            new(path, inspection, "", null, "\r\n", "Binary program. Transfers use the original bytes.", isBinary: true, sourceOffset: offset);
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

    public async Task<ProgramDocument> SaveEditsAsync(string text, MachineProfile profile, CancellationToken token = default)
    {
        if (encoding == null) throw new InvalidOperationException(ReadOnlyReason ?? "This program is read-only.");
        token.ThrowIfCancellationRequested();
        if (EncodeEdits(text) is not { } body) return this;
        if (body.Length + sourceOffset > MaxEditableBytes)
            throw new InvalidDataException("The edited file including its setup report exceeds 2 MiB.");

        // A PC save retains the hidden setup report and never applies transfer framing.
        string target = System.IO.Path.GetFullPath(Path);
        string temporary = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(target)!, $".opencnc-{Guid.NewGuid():N}.tmp");
        await using var source = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 8192, true);
        if (source.Length != Inspection.Length) throw Changed();
        var prefix = new byte[sourceOffset];
        await source.ReadExactlyAsync(prefix, token);
        bool staged = false;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true))
            {
                staged = true;
                await output.WriteAsync(prefix, token);
                await output.WriteAsync(body, token);
                output.Flush(flushToDisk: true);
            }
            var saved = await ReadAsync(Path, temporary, profile, token);
            if (saved.ReadOnlyReason != null || saved.sourceOffset != sourceOffset || saved.Text != NormalizeNewlines(text))
                throw new InvalidDataException("The edited file would reopen differently. Check the encoding and program header.");

            // Recheck by name in case another editor replaced the file while we staged the changes.
            await using var current = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 8192, true);
            if (current.Length != Inspection.Length || Convert.ToHexString(await SHA256.HashDataAsync(current, token)) != Inspection.Sha256)
                throw Changed();
            token.ThrowIfCancellationRequested();
            File.Replace(temporary, target, null);
            staged = false;
            return saved;
        }
        finally { if (staged) File.Delete(temporary); }

        IOException Changed() => new($"{System.IO.Path.GetFileName(Path)} changed on disk. Your edits are still open. Review the new file before replacing it.");
    }

    public async Task PrepareTransferAsync(string destination, string text, ProgramOptions options, CancellationToken token = default)
    {
        if (SourceTransferIssue is { } issue) throw new InvalidDataException(issue);
        var edited = EncodeEdits(text);
        await using Stream input = edited == null
            ? new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true)
            : new MemoryStream(edited, writable: false);
        if (edited == null)
        {
            var hash = await SHA256.HashDataAsync(input, token);
            if (Convert.ToHexString(hash) != Inspection.Sha256) throw new IOException("The source program changed. Open it again before sending.");
            input.Position = sourceOffset;
        }
        await ProgramFiles.PrepareAsync(input, destination, IsBinary ? new ProgramOptions() : options, token);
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
