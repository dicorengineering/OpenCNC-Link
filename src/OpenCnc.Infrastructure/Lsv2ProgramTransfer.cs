using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using OpenCnc.Core;

namespace OpenCnc.Infrastructure;

/// <summary>File-only iTNC adapter using an explicitly installed pyLSV2 runtime.</summary>
public sealed class Lsv2ProgramTransfer(MachineProfile profile, string? pythonPath) : INativeProgramTransfer
{
    private const int MaxProgramBytes = 32 * 1024 * 1024;
    private const string Worker = """
        import logging, pathlib, sys
        from importlib.metadata import version
        logging.disable(logging.CRITICAL)
        try:
            if version('pyLSV2') != '1.8.0': sys.exit(10)
            from pyLSV2 import LSV2
            from pyLSV2.const import Login, LSV2StatusCode
        except Exception:
            sys.exit(10)

        operation, host, port, timeout, directory, remote, local, maximum = sys.argv[1:]
        try:
            with LSV2(host, int(port), float(timeout), safe_mode=True, compatibility_mode=True) as cnc:
                if not cnc.login(Login.FILETRANSFER) or not cnc.change_directory(directory): sys.exit(11)
                if operation == 'probe': sys.exit(0)

                info = cnc.file_info(remote)
                if operation == 'upload':
                    if info is not None: sys.exit(12)
                    if cnc.last_error.e_code != LSV2StatusCode.T_ER_NO_FILE: sys.exit(11)
                    if not cnc.send_file(local, remote, override_file=False, binary_mode=True): sys.exit(13)
                    info = cnc.file_info(remote)
                    if info is None or info.size != pathlib.Path(local).stat().st_size: sys.exit(14)
                elif operation == 'download':
                    if info is None or info.is_directory or not 0 < info.size <= int(maximum): sys.exit(15)
                    if not cnc.recive_file(remote, local, override_file=False, binary_mode=True): sys.exit(13)
                    if pathlib.Path(local).stat().st_size != info.size: sys.exit(14)
                else:
                    sys.exit(13)
        except Exception:
            sys.exit(13)
        """;

    public Task ProbeAsync(CancellationToken token) => ExecuteAsync("probe", "", "", token);

    public Task UploadAsync(string source, string name, CancellationToken token)
    {
        var remote = ProgramPath(profile.NativeProgramDirectory, name);
        if (new FileInfo(source).Length is < 1 or > MaxProgramBytes) throw new IOException("Choose a program between 1 byte and 32 MiB.");
        return ExecuteAsync("upload", remote, source, token);
    }

    public async Task DownloadAsync(string target, string destination, CancellationToken token)
    {
        var remote = ProgramPath(profile.NativeProgramDirectory, target);
        if (File.Exists(destination)) throw new IOException("Choose a new local filename.");
        var partial = destination + ".partial-" + Guid.NewGuid().ToString("N");
        await ExecuteAsync("download", remote, partial, token);
        token.ThrowIfCancellationRequested();
        File.Move(partial, destination, false);
    }

    public static string ProgramPath(string directory, string filename)
    {
        if (!Regex.IsMatch(filename, @"\A[A-Za-z0-9_][A-Za-z0-9_. -]{0,78}\.[HI]\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new ArgumentException("Enter a HEIDENHAIN .H or .I program filename without a path.");
        var path = ValidateDirectory(directory);
        return path.EndsWith('\\') ? path + filename : path + "\\" + filename;
    }

    private static string ValidateDirectory(string path)
    {
        path = path.Replace('/', '\\').Trim();
        if (!path.StartsWith(@"TNC:\", StringComparison.OrdinalIgnoreCase) || path.Length > 240)
            throw new ArgumentException(@"Enter an iTNC program directory beginning with TNC:\.");
        var segments = path[5..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => !Regex.IsMatch(segment, @"\A[A-Za-z0-9_][A-Za-z0-9_. -]*\z", RegexOptions.CultureInvariant)))
            throw new ArgumentException("Enter a program directory with ordinary folder names and no relative segments.");
        return @"TNC:\" + string.Join('\\', segments);
    }

    private async Task ExecuteAsync(string operation, string remote, string local, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        profile.Validate();
        string directory = ValidateDirectory(profile.NativeProgramDirectory);
        if (string.IsNullOrWhiteSpace(pythonPath) || !Path.IsPathFullyQualified(pythonPath) || !File.Exists(pythonPath))
            throw new InvalidOperationException("Set OPENCNC_LSV2_PYTHON to the Python executable with pyLSV2 1.8.0 installed, then reopen the app.");
        using var lease = EndpointLease.Acquire(profile);
        var start = new ProcessStartInfo(pythonPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var arg in new[] { "-I", "-c", Worker, operation, profile.Host, profile.Port.ToString(CultureInfo.InvariantCulture),
            profile.ConnectTimeoutSeconds.ToString(CultureInfo.InvariantCulture), directory, remote, local, MaxProgramBytes.ToString(CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start) ?? throw new IOException("Could not start the LSV2 runtime.");
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(operation == "probe" ? TimeSpan.FromSeconds(profile.ConnectTimeoutSeconds + 5) : TimeSpan.FromMinutes(5));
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
        if (process.ExitCode == 0) return;
        throw new IOException(process.ExitCode switch
        {
            10 => "Install pyLSV2 1.8.0 into the selected Python environment.",
            11 => "The iTNC denied access to the configured LSV2 program directory. Check external access and the directory.",
            12 => "The remote program already exists. Choose a new filename; existing programs are preserved.",
            14 => "LSV2 did not verify the transferred file size. Inspect any partial file before retrying.",
            15 => "The iTNC did not expose a supported program file or its size could not be verified.",
            _ => "LSV2 did not complete the operation. Check the address, external access, and control compatibility. Inspect any partial file before retrying."
        });
    }
}
