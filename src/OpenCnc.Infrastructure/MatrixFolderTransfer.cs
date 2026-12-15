using System.Security.Cryptography;
using System.Text;
using OpenCnc.Core;

namespace OpenCnc.Infrastructure;

/// <summary>Exchanges program files through an existing Mazak Data I/O folder.</summary>
public sealed class MatrixFolderTransfer(MachineProfile profile) : INativeProgramBrowser
{
    private const int PreviewLimit = 32 * 1024;

    public string InitialFolder => profile.MatrixIoFolder.Trim();

    public Task ProbeAsync(CancellationToken token) => Task.Run(() =>
    {
        using var entries = Directory.EnumerateFileSystemEntries(RequireDirectory(InitialFolder)).GetEnumerator();
        entries.MoveNext();
    }, token);

    public string? ParentFolder(string folder)
    {
        string path = Path.TrimEndingDirectorySeparator(WithinRoot(folder));
        return string.Equals(path, Root(), StringComparison.OrdinalIgnoreCase) ? null : Path.GetDirectoryName(path);
    }

    public Task<IReadOnlyList<CncDirectoryEntry>> ListDirectoryAsync(string folder, CancellationToken token) =>
        Task.Run<IReadOnlyList<CncDirectoryEntry>>(() =>
        {
            var entries = new List<CncDirectoryEntry>();
            foreach (var info in new DirectoryInfo(RequireDirectory(folder)).EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                if (info is DirectoryInfo) entries.Add(new(info.Name, info.FullName, true, null, "", true));
                else if (info is FileInfo file && profile.AllowsProgramFile(file.Name))
                    entries.Add(new(file.Name, file.FullName, false, file.Length, "", true));
                if (entries.Count > short.MaxValue) throw new IOException("The HD I/O folder has too many entries to display.");
            }
            return entries.OrderByDescending(entry => entry.IsDirectory)
                .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }, token);

    public async Task<(string Text, bool Truncated)> PreviewAsync(CncDirectoryEntry entry, CancellationToken token)
    {
        string path = await Task.Run(() => RequireFile(entry), token);
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        bool truncated = input.Length > PreviewLimit;
        var bytes = new byte[(int)Math.Min(input.Length, PreviewLimit)];
        await input.ReadExactlyAsync(bytes, token);
        try
        {
            var encoding = Encoding.GetEncoding(profile.Program.EncodingName, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            var text = new char[encoding.GetMaxCharCount(bytes.Length)];
            encoding.GetDecoder().Convert(bytes, text, !truncated, out _, out int chars, out _);
            string preview = new string(text, 0, chars).TrimStart('\ufeff');
            if (preview.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                throw new InvalidDataException("This program contains binary data. Use Save to PC to copy it.");
            return (preview, truncated);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("The program could not be previewed with the profile's text encoding. Use Save to PC to copy it.", ex);
        }
    }

    public Task UploadAsync(string source, string name, CancellationToken token) =>
        UploadToFolderAsync(source, name, InitialFolder, token);

    public Task UploadToFolderAsync(string source, string name, string folder, CancellationToken token) =>
        Task.Run(() => CopyNewProgramAsync(source, ResolveProgram(folder, name), token), token);

    public Task DownloadAsync(string target, string destination, CancellationToken token) =>
        Task.Run(() => CopyNewProgramAsync(RequireFile(ResolveProgram(InitialFolder, target)), destination, token), token);

    public Task DownloadEntryAsync(CncDirectoryEntry entry, string destination, CancellationToken token) =>
        Task.Run(() => CopyNewProgramAsync(RequireFile(entry), destination, token), token);

    private string ResolveProgram(string folder, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name)
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || name.EndsWith(' ')
            || !profile.AllowsProgramFile(name))
            throw new ArgumentException("Choose a filename with an extension allowed by this Mazak profile.");
        return Path.Combine(RequireDirectory(folder), name);
    }

    private string RequireFile(CncDirectoryEntry entry)
    {
        if (entry.IsDirectory || !entry.CanOpen || !profile.AllowsProgramFile(entry.Name))
            throw new ArgumentException("Select a program file in the HD I/O folder.");
        string path = WithinRoot(entry.FullPath);
        string expected = ResolveProgram(Path.GetDirectoryName(path)!, entry.Name);
        if (!string.Equals(path, expected, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select a program file in the HD I/O folder.");
        return RequireFile(path);
    }

    private static string RequireFile(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Select an ordinary program file in the HD I/O folder.");
        return path;
    }

    private string Root()
    {
        string path = InitialFolder;
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new ArgumentException("Choose an existing HD I/O folder on a local drive or network share.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private string WithinRoot(string path)
    {
        string root = Root();
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Choose a path inside the HD I/O folder.");
        string fullPath = Path.GetFullPath(path);
        string relative = Path.GetRelativePath(root, fullPath);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Choose a path inside the HD I/O folder.");
        return fullPath;
    }

    private string RequireDirectory(string folder)
    {
        string path = WithinRoot(folder);
        string parent = Root();
        string relative = Path.GetRelativePath(parent, path);
        if ((File.GetAttributes(parent) & FileAttributes.Directory) == 0)
            throw new IOException("The Mazak HD I/O path must be an existing folder.");
        if (relative == ".") return path;
        foreach (string segment in relative.Split(Path.DirectorySeparatorChar))
        {
            parent = Path.Combine(parent, segment);
            if ((File.GetAttributes(parent) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new IOException("Choose an ordinary subfolder inside the HD I/O folder.");
        }
        return path;
    }

    private static async Task CopyNewProgramAsync(string source, string destination, CancellationToken token)
    {
        if (File.Exists(destination)) throw new IOException("A program with that name already exists. Choose a new destination name.");
        string partial = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, $".opencnc-{Guid.NewGuid():N}.partial");
        bool created = false;
        try
        {
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            if (input.Length == 0) throw new IOException("The program file is empty.");
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                created = true;
                await input.CopyToAsync(output, token);
            }
            input.Position = 0;
            byte[] expected = await SHA256.HashDataAsync(input, token);
            await using (var copied = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            {
                byte[] actual = await SHA256.HashDataAsync(copied, token);
                if (!expected.AsSpan().SequenceEqual(actual))
                    throw new IOException("The copied program did not match the source.");
            }
            token.ThrowIfCancellationRequested();
            File.Move(partial, destination, overwrite: false);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(partial); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
