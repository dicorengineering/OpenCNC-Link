using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using OpenCnc.Core;

namespace OpenCnc.Infrastructure;

public sealed class FocasProgramTransfer : INativeProgramTransfer
{
    private const short BufferFull = 10;
    private const int MaxProgramBytes = 32 * 1024 * 1024;
    private readonly MachineProfile profile;
    private readonly Func<IFocasProgramSession> open;

    public FocasProgramTransfer(MachineProfile profile, string? libraryPath) : this(profile, () =>
    {
        if (string.IsNullOrWhiteSpace(libraryPath) || !Path.IsPathFullyQualified(libraryPath) || !File.Exists(libraryPath))
            throw new InvalidOperationException("Install FANUC's x64 FOCAS2 library and set OPENCNC_FOCAS_DLL to the full path of Fwlib64.dll, then reopen the app.");
        return new Session(libraryPath, profile);
    }) { }

    internal FocasProgramTransfer(MachineProfile profile, Func<IFocasProgramSession> open)
    {
        this.profile = profile;
        this.open = open;
    }

    public Task ProbeAsync(CancellationToken token) => RunAsync(_ => { }, token);

    public async Task UploadAsync(string source, string name, CancellationToken token)
    {
        var bytes = await ReadProgramAsync(source, token);
        ValidateProgram(bytes);
        await RunAsync(session =>
        {
            Check(session.StartWrite(), "start program upload");
            var chunk = new byte[4096];
            int offset = 0;
            var progress = Stopwatch.StartNew();
            while (offset < bytes.Length)
            {
                token.ThrowIfCancellationRequested();
                int length = Math.Min(bytes.Length - offset, chunk.Length);
                bytes.AsSpan(offset, length).CopyTo(chunk);
                int accepted = length;
                short result = session.Write(ref accepted, chunk);
                if (result == BufferFull) { WaitForBuffer(progress, token); continue; }
                Check(result, "write program data");
                if (accepted < 0 || accepted > length) throw new IOException("FOCAS returned an invalid write count.");
                if (accepted == 0) { WaitForBuffer(progress, token); continue; }
                offset += accepted;
                progress.Restart();
            }
            token.ThrowIfCancellationRequested();
            // Finalization can report rejection after the last data block was accepted.
            Check(session.EndWrite(), "finalize program upload");
        }, token);
    }

    public async Task DownloadAsync(string target, string destination, CancellationToken token)
    {
        var match = Regex.Match(target.Trim(), @"\A[Oo]?([0-9]{1,8})\z", RegexOptions.CultureInvariant);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out int number) || number == 0)
            throw new ArgumentException("Enter one FANUC program number, for example O1001.");

        string partial = destination + ".partial-" + Guid.NewGuid().ToString("N");
        if (File.Exists(destination)) throw new IOException("Choose a new local filename.");
        await RunAsync(session =>
        {
            Check(session.StartRead(number), "request program");
            var buffer = new byte[4096];
            var progress = Stopwatch.StartNew();
            using var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            byte last = 0;
            int delimiters = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count = buffer.Length;
                short result = session.Read(ref count, buffer);
                if (result == BufferFull) { WaitForBuffer(progress, token); continue; }
                Check(result, "read program data");
                if (count < 0 || count > buffer.Length || output.Length + count > MaxProgramBytes)
                    throw new IOException("FOCAS returned invalid or oversized program data.");
                if (count == 0) { WaitForBuffer(progress, token); continue; }
                for (int i = 0; i < count; i++)
                {
                    byte value = buffer[i];
                    if (value == '%') delimiters++;
                    if (value is not (9 or 10 or 13 or 32)) last = value;
                }
                output.Write(buffer, 0, count);
                if (last == '%' && delimiters >= 2) break;
                progress.Restart();
            }
            Check(session.EndRead(), "finalize program download");
        }, token);
        token.ThrowIfCancellationRequested();
        if (ValidateProgram(await ReadProgramAsync(partial, token)) != number)
            throw new IOException("The CNC returned a different O-number. The downloaded data was retained as a partial file.");
        File.Move(partial, destination, false);
    }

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
    private sealed class Session : IFocasProgramSession
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate short Connect([MarshalAs(UnmanagedType.LPStr)] string host, ushort port, int timeout, out ushort handle);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short End(ushort handle);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short BeginWrite(ushort handle, short kind);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short BeginRead(ushort handle, short kind, int first, int last);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate short Transfer(ushort handle, ref int length, [In, Out] byte[] bytes);

        private readonly nint module;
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
            module = NativeLibrary.Load(path, typeof(FocasProgramTransfer).Assembly,
                DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.SafeDirectories);
            try
            {
                free = Export<End>("cnc_freelibhndl");
                startWrite = Export<BeginWrite>("cnc_dwnstart3");
                write = Export<Transfer>("cnc_download3");
                endWrite = Export<End>("cnc_dwnend3");
                startRead = Export<BeginRead>("cnc_upstart3");
                read = Export<Transfer>("cnc_upload3");
                endRead = Export<End>("cnc_upend3");
                Check(Export<Connect>("cnc_allclibhndl3")(profile.Host, (ushort)profile.Port, profile.ConnectTimeoutSeconds, out handle), "connect to the CNC");
            }
            catch { NativeLibrary.Free(module); throw; }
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
            finally { NativeLibrary.Free(module); }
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
