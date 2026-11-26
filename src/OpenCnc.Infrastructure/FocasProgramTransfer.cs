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
            throw new InvalidOperationException("Install FANUC's Windows x64 FOCAS2 package, then select its Fwlib64.dll in OpenCNC Link Settings.");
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

    private async Task UploadProgramAsync(string source, string? folder, CancellationToken token, Action? beforeWrite = null)
    {
        var bytes = await ReadProgramAsync(source, token);
        int number = ValidateProgram(bytes);
        await RunAsync(session =>
        {
            var folderSession = folder == null ? null : RequireFolders(session);
            if (folderSession != null && ReadDirectory(folderSession, folder!, token).Any(entry => TryProgramNumber(entry.Name) == number && !entry.IsDirectory))
                throw new IOException($"Program O{number} already exists in {folder}.");
            token.ThrowIfCancellationRequested();
            beforeWrite?.Invoke();
            Check(folderSession == null ? session.StartWrite() : folderSession.StartFolderWrite(folder!), "start program upload");
            var chunk = new byte[4096];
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
                Check(result, "write program data");
                if (accepted < 0 || accepted > length) throw new IOException("FOCAS returned an invalid write count.");
                if (accepted == 0) { WaitForBuffer(progress, token); continue; }
                offset += accepted;
                progress.Restart();
            }
            token.ThrowIfCancellationRequested();
            // Finalization can report rejection after the last data block was accepted.
            Check(folderSession == null ? session.EndWrite() : folderSession.EndFolderWrite(), "finalize program upload");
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
        int returned = ValidateProgram(await ReadProgramAsync(partial, token));
        if (number != null && returned != number)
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

    public static int ValidateProgram(byte[] bytes)
    {
        if (bytes.Any(value => value is not (9 or 10 or 13) && (value < 32 || value > 126)))
            throw new ArgumentException("FOCAS program transfer accepts plain ASCII program data.");
        string text = Encoding.ASCII.GetString(bytes).Trim();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (lines.Length < 3 || lines[0].Trim() != "%" || lines[^1].Trim() != "%" || text.Count(c => c == '%') != 2)
            throw new ArgumentException("FOCAS upload requires one program between opening and closing % lines.");
        string outsideComments = Regex.Replace(text, @"\([^()]*\)", "", RegexOptions.CultureInvariant);
        var programs = Regex.Matches(outsideComments, @"(?im)^\s*(?:N[0-9]+\s*)?O([0-9]{1,8})(?=[\s(]|$)");
        if (programs.Count != 1 || !int.TryParse(programs[0].Groups[1].Value, out var number) || number == 0)
            throw new ArgumentException("FOCAS upload requires a single positive O-number.");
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

    // FOCAS handles are opened, used and freed on the same worker thread. Windows C long is 32 bit.
    private sealed partial class Session : IFocasProgramSession, IFocasProgramFolderSession
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate short Connect([MarshalAs(UnmanagedType.LPStr)] string host, ushort port, int timeout, out ushort handle);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short End(ushort handle);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short BeginWrite(ushort handle, short kind);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short BeginRead(ushort handle, short kind, int first, int last);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short Transfer(ushort handle, ref int length, [In, Out] byte[] bytes);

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
}
