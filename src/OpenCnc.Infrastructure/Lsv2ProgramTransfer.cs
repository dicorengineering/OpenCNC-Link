using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using OpenCnc.Core;

namespace OpenCnc.Infrastructure;

/// <summary>File-only iTNC adapter using a private pyLSV2 runtime.</summary>
public sealed class Lsv2ProgramTransfer(MachineProfile profile, string? pythonPath) : INativeProgramDirectoryEditor
{
    private const string RootFolder = @"TNC:\";
    private const int MaxPathLength = 240;
    private const int MaxProgramBytes = 32 * 1024 * 1024;
    private const int PreviewBytes = 32 * 1024;
    private const string Worker = """
        import json, logging, pathlib, sys
        from importlib.metadata import version
        logging.disable(logging.CRITICAL)
        try:
            if version('pyLSV2') != '1.8.0': sys.exit(10)
            from pyLSV2 import LSV2
            from pyLSV2.const import CMD, Login, LSV2StatusCode, RSP
            from pyLSV2.misc import ustr_to_ba
        except Exception:
            sys.exit(10)

        operation, host, port, timeout, directory, remote, local, maximum, expected = sys.argv[1:]

        def checked_entries(cnc):
            cnc.directory_info()
            entries = cnc.directory_content()
            # pyLSV2 1.8.0 also returns an empty list on failure.
            if cnc._llcom.last_response != RSP.T_FD: sys.exit(16)
            if len(entries) > 32767: sys.exit(17)
            return entries

        def mutation_denied(cnc):
            print(cnc.last_error.e_code.name)
            sys.exit(21)

        try:
            with LSV2(host, int(port), float(timeout), safe_mode=True, compatibility_mode=True) as cnc:
                if not cnc.login(Login.FILETRANSFER) or not cnc.change_directory(directory): sys.exit(11)
                if operation == 'probe': sys.exit(0)
                if operation == 'list':
                    print(json.dumps([{
                        'Name': entry.name[:241],
                        'IsDirectory': entry.is_directory,
                        'IsProtected': entry.is_protected,
                        'Size': entry.size,
                    } for entry in checked_entries(cnc) if not entry.is_drive]))
                    sys.exit(0)

                if operation in ('mkdir', 'rmdir', 'delete'):
                    name = remote.rsplit('\\', 1)[-1]
                    entries = checked_entries(cnc)
                    if operation == 'mkdir':
                        if any(entry.name.casefold() == name.casefold() for entry in entries): sys.exit(18)
                        # The public make_directory method can create ancestors. Request just this child.
                        if cnc._send_recive(CMD.C_DM, ustr_to_ba(remote + '\\'), RSP.T_OK) is not True:
                            mutation_denied(cnc)
                        sys.exit(0)

                    selected = [entry for entry in entries if entry.name == name and not entry.is_drive]
                    if len(selected) != 1 or selected[0].is_protected: sys.exit(19)
                    entry = selected[0]
                    if operation == 'rmdir':
                        if not entry.is_directory or not cnc.change_directory(remote): sys.exit(19)
                        if any(child.name not in ('.', '..') for child in checked_entries(cnc)): sys.exit(20)
                        if not cnc.change_directory(directory): sys.exit(11)
                        if not cnc.delete_empty_directory(remote): mutation_denied(cnc)
                    else:
                        if entry.is_directory or entry.size != int(expected): sys.exit(19)
                        if not cnc.delete_file(remote): mutation_denied(cnc)
                    sys.exit(0)

                info = cnc.file_info(remote)
                if operation == 'upload':
                    if info is not None: sys.exit(12)
                    if cnc.last_error.e_code != LSV2StatusCode.T_ER_NO_FILE: sys.exit(11)
                    if not cnc.send_file(local, remote, override_file=False, binary_mode=True): sys.exit(13)
                    info = cnc.file_info(remote)
                    if info is None or info.size != pathlib.Path(local).stat().st_size: sys.exit(14)
                elif operation == 'download':
                    if info is None or info.is_directory or not 0 < info.size <= int(maximum): sys.exit(15)
                    # The iTNC reports its stored binary size. Text export can have a different length.
                    if not cnc.recive_file(remote, local, override_file=False, binary_mode=False): sys.exit(13)
                else:
                    sys.exit(13)
        except Exception:
            sys.exit(13)
        """;

    public string InitialFolder => (profile.NativeProgramDirectory ?? "").Trim().Replace('/', '\\');

    public string? ParentFolder(string folder)
    {
        string directory = ValidateDirectory(folder);
        if (directory == RootFolder) return null;
        int separator = directory.LastIndexOf('\\');
        return separator == RootFolder.Length - 1 ? RootFolder : directory[..separator];
    }

    public Task ProbeAsync(CancellationToken token) => ExecuteAsync("probe", InitialFolder, "", "", token);

    public async Task<IReadOnlyList<CncDirectoryEntry>> ListDirectoryAsync(string folder, CancellationToken token)
    {
        string directory = ValidateDirectory(folder);
        var json = await ExecuteAsync("list", directory, "", "", token);
        return ParseDirectory(directory, json);
    }

    public async Task<(string Text, bool Truncated)> PreviewAsync(CncDirectoryEntry entry, CancellationToken token)
    {
        var folder = RequireProgramEntry(entry);
        var temporary = Path.Combine(Path.GetTempPath(), $"opencnc-lsv2-{Guid.NewGuid():N}.tmp");
        try
        {
            await DownloadTextAsync(folder, entry.FullPath, temporary, token);
            await using var stream = new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);
            var bytes = new byte[(int)Math.Min(stream.Length, PreviewBytes)];
            await stream.ReadExactlyAsync(bytes, token);
            return (Encoding.Latin1.GetString(bytes), stream.Length > bytes.Length);
        }
        finally { File.Delete(temporary); }
    }

    public Task UploadAsync(string source, string name, CancellationToken token) =>
        UploadToFolderAsync(source, name, InitialFolder, token);

    public Task UploadToFolderAsync(string source, string name, string folder, CancellationToken token)
    {
        var remote = ProgramPath(folder, name);
        if (new FileInfo(source).Length is < 1 or > MaxProgramBytes) throw new IOException("Choose a program between 1 byte and 32 MiB.");
        return ExecuteAsync("upload", folder, remote, source, token);
    }

    public Task DownloadAsync(string target, string destination, CancellationToken token) =>
        DownloadFromFolderAsync(InitialFolder, target, destination, token);

    public Task DownloadFromFolderAsync(string folder, string target, string destination, CancellationToken token) =>
        DownloadProgramAsync(folder, ProgramPath(folder, target), destination, token);

    public Task DownloadEntryAsync(CncDirectoryEntry entry, string destination, CancellationToken token) =>
        DownloadProgramAsync(RequireProgramEntry(entry), entry.FullPath, destination, token);

    public bool CanCreateFolder(string parent) => parent.StartsWith(RootFolder, StringComparison.OrdinalIgnoreCase);

    public async Task<string> CreateFolderAsync(string parent, string name, CancellationToken token)
    {
        string directory = ValidateDirectory(parent);
        if (!IsSegment(name) || name != name.Trim())
            throw new ArgumentException("Enter a single iTNC folder name without path separators or wildcards.");
        string path = ValidateDirectory(ChildPath(directory, name));
        await ExecuteAsync("mkdir", directory, path, "", token);
        return path;
    }

    public Task DeleteEntryAsync(CncDirectoryEntry entry, CancellationToken token)
    {
        if (entry is not Lsv2BrowserEntry { CanDelete: true })
            throw new ArgumentException("Select one accessible HEIDENHAIN program or folder to delete.");
        if (!entry.IsDirectory)
            return ExecuteAsync("delete", RequireProgramEntry(entry), entry.FullPath, "", token, entry.Size!.Value);
        string path = ValidateDirectory(entry.FullPath);
        string? parent = ParentFolder(path);
        if (parent == null || !IsSegment(entry.Name) || path != entry.FullPath || path != ChildPath(parent, entry.Name))
            throw new ArgumentException("Select a subfolder within TNC: to remove.");
        return ExecuteAsync("rmdir", parent, path, "", token);
    }

    private async Task DownloadProgramAsync(string directory, string remote, string destination, CancellationToken token)
    {
        if (File.Exists(destination)) throw new IOException("Choose a new local filename.");
        var partial = destination + ".partial-" + Guid.NewGuid().ToString("N");
        await DownloadTextAsync(directory, remote, partial, token);
        token.ThrowIfCancellationRequested();
        File.Move(partial, destination, false);
    }

    private async Task DownloadTextAsync(string directory, string remote, string local, CancellationToken token)
    {
        await ExecuteAsync("download", directory, remote, local, token);
        await ValidateTextExportAsync(local, token);
    }

    internal static async Task ValidateTextExportAsync(string path, CancellationToken token)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        if (input.Length is < 1 or > MaxProgramBytes)
            throw new IOException("The iTNC text export must be between 1 byte and 32 MiB.");
        var buffer = new byte[8192];
        int count;
        while ((count = await input.ReadAsync(buffer, token)) > 0)
        {
            for (int index = 0; index < count; index++)
            {
                byte value = buffer[index];
                if (value == 127 || value < 32 && value is not (9 or 10 or 13))
                    throw new IOException("The iTNC returned binary data where a readable program was expected.");
            }
        }
    }

    public static string ProgramPath(string directory, string filename)
    {
        if (!IsProgramName(filename))
            throw new ArgumentException("Enter a HEIDENHAIN .H or .I program filename without a path.");
        var path = ChildPath(ValidateDirectory(directory), filename);
        if (path.Length > MaxPathLength) throw new ArgumentException("The iTNC program path is too long.");
        return path;
    }

    internal static IReadOnlyList<CncDirectoryEntry> ParseDirectory(string directory, string json)
    {
        var entries = JsonSerializer.Deserialize<Lsv2DirectoryItem[]>(json)
            ?? throw new IOException("The iTNC did not return usable directory information.");
        return entries.Where(entry => !string.IsNullOrWhiteSpace(entry.Name) && entry.Name is not ("." or ".."))
            .Select(entry =>
            {
                string path = ChildPath(directory, entry.Name);
                bool canOpen = !entry.IsProtected && IsSegment(entry.Name) && path.Length <= MaxPathLength
                    && (entry.IsDirectory || (IsProgramName(entry.Name) && entry.Size is > 0 and <= MaxProgramBytes));
                return new Lsv2BrowserEntry(entry.Name, path, entry.IsDirectory, entry.IsDirectory ? null : entry.Size, canOpen);
            })
            .OrderByDescending(entry => entry.IsDirectory).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string RequireProgramEntry(CncDirectoryEntry entry)
    {
        int separator = entry.FullPath.LastIndexOf('\\');
        if (!entry.IsDirectory && entry.CanOpen && separator >= 0)
        {
            var directory = entry.FullPath[..(separator + 1)];
            if (entry.FullPath == ProgramPath(directory, entry.Name)) return directory;
        }
        throw new ArgumentException("Select an accessible HEIDENHAIN program.");
    }

    private static string ChildPath(string directory, string name) => directory.EndsWith('\\') ? directory + name : directory + "\\" + name;

    private static bool IsProgramName(string name) => name.Length > 2 && IsSegment(name) &&
        (name.EndsWith(".H", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".I", StringComparison.OrdinalIgnoreCase));

    private static bool IsSegment(string name) => name.Length > 0 && name is not ("." or "..")
        && !name.EndsWith('.') && !name.EndsWith(' ')
        && name.All(c => c <= '\u00ff' && !char.IsControl(c) && c is not ('/' or '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*'));

    private static string ValidateDirectory(string path)
    {
        path = path.Replace('/', '\\').Trim();
        if (!path.StartsWith(RootFolder, StringComparison.OrdinalIgnoreCase) || path.Length > MaxPathLength)
            throw new ArgumentException(@"Enter an iTNC program directory beginning with TNC:\.");
        var segments = path[RootFolder.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (!segments.All(IsSegment))
            throw new ArgumentException("Enter a program directory with ordinary folder names and no relative segments.");
        return RootFolder + string.Join('\\', segments);
    }

    private async Task<string> ExecuteAsync(string operation, string directory, string remote, string local, CancellationToken token, long expectedSize = 0)
    {
        token.ThrowIfCancellationRequested();
        profile.Validate();
        directory = ValidateDirectory(directory);
        if (string.IsNullOrWhiteSpace(pythonPath) || !Path.IsPathFullyQualified(pythonPath) || !File.Exists(pythonPath))
            throw new InvalidOperationException("The HEIDENHAIN runtime is missing. Reinstall OpenCNC Link or extract the complete portable package. Source builds can use OPENCNC_LSV2_PYTHON.");
        using var lease = EndpointLease.Acquire(profile);
        var start = new ProcessStartInfo(pythonPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var arg in new[] { "-I", "-B", "-c", Worker, operation, profile.Host, profile.Port.ToString(CultureInfo.InvariantCulture),
            profile.ConnectTimeoutSeconds.ToString(CultureInfo.InvariantCulture), directory, remote, local, MaxProgramBytes.ToString(CultureInfo.InvariantCulture),
            expectedSize.ToString(CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start) ?? throw new IOException("Could not start the LSV2 runtime.");
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        var stdout = process.StandardOutput.ReadToEndAsync();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(operation is "probe" or "list" ? TimeSpan.FromSeconds(profile.ConnectTimeoutSeconds + 10) : TimeSpan.FromMinutes(5));
        try { await process.WaitForExitAsync(deadline.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
            await process.WaitForExitAsync();
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("LSV2 operation timed out. Inspect the CNC and any partial file before retrying.");
        }
        await Task.WhenAll(stderr, stdout);
        string output = await stdout;
        if (process.ExitCode == 0) return output;
        throw new IOException(process.ExitCode switch
        {
            10 => "The HEIDENHAIN runtime could not load pyLSV2 1.8.0. Reinstall OpenCNC Link or check the Python environment used by this build.",
            11 => "The iTNC denied access to the configured LSV2 program directory. Check external access and the directory.",
            12 => "The remote program already exists. Choose a new filename; existing programs are preserved.",
            14 => "LSV2 did not verify the transferred file size. Inspect any partial file before retrying.",
            15 => "The iTNC did not expose a supported program file or its size could not be verified.",
            16 => "The iTNC did not complete the directory listing. Check access to the folder and refresh.",
            17 => "The iTNC directory has too many entries to display.",
            18 => "An entry with that name already exists in this iTNC folder.",
            19 => "The selected iTNC entry changed or is protected. Refresh the folder and select it again.",
            20 => "The iTNC folder must be empty before it can be removed.",
            21 => output.Trim() switch
            {
                "T_ER_NO_PRIV" or "T_ER_FILE_ACCESS" => "The iTNC denied permission to change this entry. Check the folder's external file access.",
                "T_ER_DEL_DIR" => "The iTNC folder is in use or is not empty.",
                "T_ER_FILE_EXISTS" => "An entry with that name already exists in this iTNC folder.",
                "T_ER_NO_DELETE" => "The iTNC could not delete the entry because it is in use or protected.",
                _ => "The iTNC denied the change. Refresh the folder to check the result."
            },
            _ => "LSV2 did not complete the operation. Check the address, external access, and control compatibility. Inspect any partial file before retrying."
        });
    }

    private sealed record Lsv2DirectoryItem(string Name, bool IsDirectory, bool IsProtected, long Size);
    private sealed record Lsv2BrowserEntry(string Name, string FullPath, bool IsDirectory, long? Size, bool CanOpen)
        : CncDirectoryEntry(Name, FullPath, IsDirectory, Size, "", CanOpen)
    {
        public override bool CanDelete => CanOpen;
    }
}
