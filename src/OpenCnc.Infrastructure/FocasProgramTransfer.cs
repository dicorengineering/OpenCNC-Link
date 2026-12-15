using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using OpenCnc.Core;

namespace OpenCnc.Infrastructure;

public sealed partial class FocasProgramTransfer : INativeProgramTransfer
{
    private const short BufferFull = 10;
    private const int MaxProgramBytes = 32 * 1024 * 1024;
    private readonly MachineProfile profile;
    private readonly Func<IFocasProgramSession> open;

    public FocasProgramTransfer(MachineProfile profile, string? libraryPath) : this(profile, () =>
    {
        if (string.IsNullOrWhiteSpace(libraryPath) || !Path.IsPathFullyQualified(libraryPath) || !File.Exists(libraryPath))
            throw new InvalidOperationException("The FANUC FOCAS2 runtime is missing. Run OpenCNC Link Setup with FANUC FOCAS2 support selected.");
        try { return new Session(libraryPath, profile); }
        catch (BadImageFormatException ex) { throw new IOException("OpenCNC Link requires the Windows x64 FOCAS2 DLLs.", ex); }
        catch (DllNotFoundException ex) { throw new IOException("FOCAS2 could not load. Keep Fwlib64.dll with the matching Ethernet and control-series DLLs from its package.", ex); }
    }) { }

    internal FocasProgramTransfer(MachineProfile profile, Func<IFocasProgramSession> open)
    {
        this.profile = profile;
        this.open = open;
    }

    public Task ProbeAsync(CancellationToken token) => RunAsync(_ => { }, token);

    public Task UploadAsync(string source, string name, CancellationToken token) => UploadProgramAsync(source, null, token);

    public Task UploadToCurrentFolderAsync(string source, CancellationToken token, Action beforeWrite, Action<int> onBytesAccepted) =>
        UploadProgramAsync(source, null, token, beforeWrite, onBytesAccepted);

    private async Task UploadProgramAsync(string source, string? folder, CancellationToken token, Action? beforeWrite = null,
        Action<int>? onBytesAccepted = null)
    {
        var (identity, bytes) = PrepareUpload(await ReadProgramAsync(source, token), allowNamed: folder != null);
        await RunAsync(session =>
        {
            var folderSession = folder == null ? null : RequireFolders(session);
            if (folderSession != null && ReadDirectory(folderSession, folder!, token).Any(entry => !entry.IsDirectory && SameProgramName(identity, entry.Name)))
                throw new IOException($"Program {identity} already exists in {folder}.");
            token.ThrowIfCancellationRequested();
            beforeWrite?.Invoke();
            Check(folderSession == null ? session.StartWrite() : folderSession.StartFolderWrite(folder!), "start program upload");
            var chunk = new byte[1280];
            int offset = 0;
            var progress = Stopwatch.StartNew();
            while (offset < bytes.Length)
            {
                token.ThrowIfCancellationRequested();
                int length = Math.Min(bytes.Length - offset, chunk.Length);
                bytes.AsSpan(offset, length).CopyTo(chunk);
                int accepted = length;
                short result = folderSession == null ? session.Write(ref accepted, chunk) : folderSession.WriteFolderProgram(ref accepted, chunk);
                if (result == BufferFull) { WaitForBuffer(progress, token); continue; }
                CheckUpload(session, result, "write program data");
                if (accepted < 0 || accepted > length) throw new IOException("FOCAS returned an invalid write count.");
                if (accepted == 0) { WaitForBuffer(progress, token); continue; }
                offset += accepted;
                onBytesAccepted?.Invoke(offset);
                progress.Restart();
            }
            token.ThrowIfCancellationRequested();
            // Finalization can report rejection after the last data block was accepted.
            CheckUpload(session, folderSession == null ? session.EndWrite() : folderSession.EndFolderWrite(), "finalize program upload");
        }, token);
    }

    public async Task DownloadAsync(string target, string destination, CancellationToken token)
    {
        var number = TryProgramNumber(target.Trim()) ?? throw new ArgumentException("Enter one FANUC program number, for example O1001.");
        await SaveProgramAsync(destination, number, token, (session, output) =>
        {
            Check(session.StartRead(number), "request program");
            ReadProgram(session.Read, session.EndRead, output, MaxProgramBytes, false, token);
        });
    }

    private async Task SaveProgramAsync(string destination, int? number, CancellationToken token, Action<IFocasProgramSession, Stream> readProgram)
    {
        string partial = destination + ".partial-" + Guid.NewGuid().ToString("N");
        if (File.Exists(destination)) throw new IOException("Choose a new local filename.");
        await RunAsync(session =>
        {
            using var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            readProgram(session, output);
        }, token);
        token.ThrowIfCancellationRequested();
        string text = ValidateProgramEnvelope(await ReadProgramAsync(partial, token), "download");
        if (number is int expected && RequireProgramNumber(text, "download") != expected)
            throw new IOException("The CNC returned a different O-number. The downloaded data was retained as a partial file.");
        File.Move(partial, destination, false);
    }

    private delegate short ReadChunk(ref int count, byte[] bytes);

    private bool ReadProgram(ReadChunk read, Func<short> finish, Stream output, int limit, bool preview, CancellationToken token)
    {
        var bytes = new byte[4096];
        var progress = Stopwatch.StartNew();
        byte last = 0;
        int delimiters = 0;
        Exception? failure = null;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count = bytes.Length;
                short result = read(ref count, bytes);
                if (result == BufferFull) { WaitForBuffer(progress, token); continue; }
                Check(result, "read program data");
                if (count < 0 || count > bytes.Length || (!preview && output.Length + count > limit))
                    throw new IOException("FOCAS returned invalid or oversized program data.");
                if (count == 0) { WaitForBuffer(progress, token); continue; }
                int retained = (int)Math.Min(count, limit - output.Length);
                for (int i = 0; i < retained; i++)
                {
                    byte value = bytes[i];
                    if (value == '%') delimiters++;
                    if (value is not (9 or 10 or 13 or 32)) last = value;
                }
                output.Write(bytes, 0, retained);
                if (last == '%' && delimiters >= 2 && retained == count) return false;
                if (preview && output.Length == limit) return true;
                progress.Restart();
            }
        }
        catch (Exception ex) { failure = ex; throw; }
        finally
        {
            try { Check(finish(), "finalize program download"); }
            catch when (failure != null) { }
        }
    }

    private static int? TryProgramNumber(string name) =>
        Regex.IsMatch(name, @"\A[Oo]?[0-9]{1,8}\z", RegexOptions.CultureInvariant) && int.TryParse(name.TrimStart('O', 'o'), out int number) && number > 0 ? number : null;

    private static bool SameProgramName(string identity, string entry) => string.Equals(identity, entry, StringComparison.OrdinalIgnoreCase)
        || TryProgramNumber(identity) is int number && TryProgramNumber(entry) == number;

    private Task RunAsync(Action<IFocasProgramSession> operation, CancellationToken token) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        profile.Validate();
        using var lease = EndpointLease.Acquire(profile);
        using var session = open();
        token.ThrowIfCancellationRequested();
        operation(session);
    }, token);

    private static async Task<byte[]> ReadProgramAsync(string path, CancellationToken token)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);
        if (input.Length is < 1 or > MaxProgramBytes) throw new IOException("FOCAS program must be between 1 byte and 32 MiB.");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, token);
        return bytes;
    }

    public static int ValidateProgram(byte[] bytes) => RequireProgramNumber(UploadBody(bytes), "upload");

    private static (string Identity, byte[] Payload) PrepareUpload(byte[] bytes, bool allowNamed)
    {
        string body = UploadBody(bytes);
        string identity = ReadUploadIdentity(body);
        if (!allowNamed && TryProgramNumber(identity) == null)
            throw new ArgumentException("Choose an explicit CNC destination folder to upload a named FANUC program.");
        // The FOCAS download API expects an initial LF and a final %, independent of the PC file framing.
        return (identity, Encoding.ASCII.GetBytes("\n" + body + "\n%"));
    }

    private static string ReadUploadIdentity(string body)
    {
        string outsideComments = Regex.Replace(body, @"\([^()]*\)", "", RegexOptions.CultureInvariant);
        var identities = FanucProgramHeader.FindAll(outsideComments);
        if (identities.Count != 1)
            throw new ArgumentException("Choose one FANUC program with an O-number or a <program name> header.");

        var header = identities[0];
        if (header.Groups["number"].Success && int.TryParse(header.Groups["number"].Value, out int number) && number > 0)
            return "O" + number;
        string name = header.Groups["name"].Value;
        if (name.Length == 0 || name != name.Trim() || !IsPathSegment(name) || !outsideComments.AsSpan(0, header.Index).Trim().IsEmpty
            || TryProgramNumber(name) != null)
            throw new ArgumentException("Use a positive O-number or a valid <program name> at the start of the FANUC program.");
        return name;
    }

    private static string UploadBody(byte[] bytes)
    {
        ReadOnlySpan<byte> input = bytes;
        ReadOnlySpan<byte> utf8Marker = [0xEF, 0xBB, 0xBF];
        if (input.StartsWith(utf8Marker)) input = input[utf8Marker.Length..];
        while (!input.IsEmpty && input[^1] is 9 or 10 or 13 or 32) input = input[..^1];
        if (!input.IsEmpty && input[^1] == 0x1A) input = input[..^1];

        string text = ReadAsciiProgram(input).Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
        if (!text.EndsWith('%')) throw new ArgumentException("A complete FANUC file must end with a % marker.");

        var body = text.AsSpan(0, text.Length - 1);
        int lastNewline = body.LastIndexOf('\n');
        if (lastNewline >= 0 && body[(lastNewline + 1)..].Trim().IsEmpty) body = body[..lastNewline];
        var beginning = body.TrimStart();
        if (beginning.StartsWith("%", StringComparison.Ordinal))
        {
            body = beginning[1..];
            int newline = body.IndexOf('\n');
            var first = (newline < 0 ? body : body[..newline]).Trim();
            if (first.IsEmpty) body = newline < 0 ? [] : body[(newline + 1)..];
            else if (!Regex.IsMatch(first, @"\A(?:[Oo][ \t]*[0-9]|<)"))
                throw new ArgumentException("Put the opening % on its own line or next to the FANUC program header.");
        }

        int extra = body.IndexOf('%');
        if (extra >= 0)
            throw new ArgumentException($"FANUC found an extra % on program line {body[..extra].Count('\n') + 1}. Send one program per file and check the extra marker.");
        return body.TrimStart('\n').ToString();
    }

    private static string ReadAsciiProgram(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
            if (value is not (9 or 10 or 13) && (value < 32 || value > 126))
                throw new ArgumentException("FOCAS program transfer accepts plain ASCII program data.");
        return Encoding.ASCII.GetString(bytes);
    }

    private static string ValidateProgramEnvelope(byte[] bytes, string operation)
    {
        string text = ReadAsciiProgram(bytes).Trim();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (lines.Length < 3 || lines[0].Trim() != "%" || lines[^1].Trim() != "%" || text.Count(c => c == '%') != 2
            || string.IsNullOrWhiteSpace(text[1..^1]))
            throw new ArgumentException($"FOCAS {operation} requires one program between opening and closing % lines.");
        return text;
    }

    private static int RequireProgramNumber(string text, string operation)
    {
        string outsideComments = Regex.Replace(text, @"\([^()]*\)", "", RegexOptions.CultureInvariant);
        var programs = FanucProgramHeader.FindAll(outsideComments);
        if (programs.Count != 1 || !int.TryParse(programs[0].Groups["number"].Value, out var number) || number == 0)
            throw new ArgumentException($"FOCAS {operation} requires a single positive O-number.");
        return number;
    }

    private void WaitForBuffer(Stopwatch progress, CancellationToken token)
    {
        if (progress.Elapsed.TotalSeconds >= profile.Pacing.WriteTimeoutSeconds) throw new TimeoutException("FOCAS transfer stopped making progress. Inspect the CNC before retrying.");
        token.WaitHandle.WaitOne(25);
        token.ThrowIfCancellationRequested();
    }

    private static void Check(short code, string action)
    {
        if (code == 0) return;
        throw new IOException($"FOCAS could not {action} (status {code}). Check the control's Ethernet settings, program access and alarms.");
    }

    private static void CheckUpload(IFocasProgramSession session, short code, string action)
    {
        if (code == 5 && session.ReadErrorDetail() is short detail)
        {
            string reason = detail switch
            {
                1 => "The CNC rejected a character in the program.",
                2 => "The CNC rejected a block length under TV check.",
                3 => "The CNC program directory is full.",
                4 => "A program with that identity already exists.",
                5 => "A program with that identity is selected at the CNC.",
                _ => "The CNC rejected the program data."
            };
            throw new IOException($"FOCAS could not {action} (status {code}, detail {detail}). {reason}");
        }
        Check(code, action);
    }

    // FOCAS handles are opened, used and freed on the same worker thread. Windows C long is 32 bit.
    private sealed partial class Session : IFocasProgramSession, IFocasProgramFolderSession
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate short Connect([MarshalAs(UnmanagedType.LPStr)] string host, ushort port, int timeout, out ushort handle);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short End(ushort handle);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short BeginWrite(ushort handle, short kind);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short BeginRead(ushort handle, short kind, int first, int last);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short Transfer(ushort handle, ref int length, [In, Out] byte[] bytes);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate short DetailError(ushort handle, out ErrorData error);
        [StructLayout(LayoutKind.Sequential)] private struct ErrorData { public short Number, Detail; }

        private readonly nint module;
        private readonly nint ethernetModule;
        private readonly End free;
        private readonly ushort handle;
        private readonly BeginWrite startWrite;
        private readonly BeginRead startRead;
        private readonly Transfer write;
        private readonly Transfer read;
        private readonly End endWrite;
        private readonly End endRead;

        public Session(string path, MachineProfile profile)
        {
            const DllImportSearchPath search = DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.SafeDirectories;
            var assembly = typeof(FocasProgramTransfer).Assembly;
            string ethernetPath = Path.Combine(Path.GetDirectoryName(path)!, "Fwlibe64.dll");
            // FANUC resolves the Ethernet DLL dynamically. Load the selected package's copy before opening a handle.
            if (File.Exists(ethernetPath)) ethernetModule = NativeLibrary.Load(ethernetPath, assembly, search);
            try
            {
                module = NativeLibrary.Load(path, assembly, search);
                free = Export<End>("cnc_freelibhndl");
                startWrite = Export<BeginWrite>("cnc_dwnstart3");
                write = Export<Transfer>("cnc_download3");
                endWrite = Export<End>("cnc_dwnend3");
                startRead = Export<BeginRead>("cnc_upstart3");
                read = Export<Transfer>("cnc_upload3");
                endRead = Export<End>("cnc_upend3");
                Check(Export<Connect>("cnc_allclibhndl3")(profile.Host, (ushort)profile.Port, profile.ConnectTimeoutSeconds, out handle), "connect to the CNC");
            }
            catch { FreeModules(); throw; }
        }

        private T Export<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(module, name));

        public short StartWrite() => startWrite(handle, 0);
        public short Write(ref int count, byte[] bytes) => write(handle, ref count, bytes);
        public short EndWrite() => endWrite(handle);
        public short StartRead(int number) => startRead(handle, 0, number, number);
        public short Read(ref int count, byte[] bytes) => read(handle, ref count, bytes);
        public short EndRead() => endRead(handle);
        public short? ReadErrorDetail() => NativeLibrary.TryGetExport(module, "cnc_getdtailerr", out var address)
            && Marshal.GetDelegateForFunctionPointer<DetailError>(address)(handle, out var error) == 0 ? error.Number : null;

        public void Dispose()
        {
            try { free(handle); }
            finally { FreeModules(); }
        }

        private void FreeModules()
        {
            if (module != 0) NativeLibrary.Free(module);
            if (ethernetModule != 0) NativeLibrary.Free(ethernetModule);
        }
    }
}

internal interface IFocasProgramSession : IDisposable
{
    short StartWrite();
    short Write(ref int count, byte[] bytes);
    short EndWrite();
    short StartRead(int programNumber);
    short Read(ref int count, byte[] bytes);
    short EndRead();
    short? ReadErrorDetail() => null;
}
