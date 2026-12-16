using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Xml.Linq;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

internal sealed class NotepadPlusPlusEditor : IDisposable
{
    private static readonly UTF8Encoding DraftEncoding = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
    private static readonly string Executable = Path.Combine(AppContext.BaseDirectory, "Runtimes", "NotepadPlusPlus", "notepad++.exe");
    private static readonly uint PaletteChanged = RegisterWindowMessageW("OpenCncLink.EditorColors.1");
    private static readonly uint EditorCommand = RegisterWindowMessageW("OpenCncLink.EditorCommand.1");
    private readonly string directory = Path.GetFullPath(Path.Combine(App.DataDirectory, "NotepadPlusPlus"));
    private readonly Dictionary<string, Session> sessions = new(StringComparer.OrdinalIgnoreCase);
    private HwndSource? receiver;

    internal sealed record Session(MachineItem Machine, MachineProfile Profile, ProgramDocument Program,
        string Path, string Token, Process Process)
    {
        public ProgramDocument Program { get; set; } = Program;
        internal nint Window { get; set; }
        internal nint CommandTarget { get; set; }
        internal bool PendingSave { get; set; }
        internal bool Parked { get; set; }
        internal long Revision { get; set; }
        internal string TransferText { get; set; } = Program.Text;
    }

    internal event Action<Session, bool, long>? DraftChanged;
    internal event Action<Session, string>? AcceptFailed;
    internal event Action? ColorsRequested;

    internal bool IsAvailable => File.Exists(Executable);
    internal IEnumerable<Session> LiveSessions => sessions.Values.Where(session => !session.Process.HasExited);

    internal void SourceSaved(MachineItem machine, ProgramDocument source, ProgramDocument saved)
    {
        string previous = DraftPath(machine.Profile, source);
        if (!sessions.Remove(previous, out var session)) return;
        session.Program = saved;
        sessions[DraftPath(machine.Profile, saved)] = session;
    }

    internal enum DraftAction : uint { State = 0x4F430108, Save, Discard }

    internal int LinkedDraft(Session session, DraftAction action)
    {
        if (receiver == null || session.CommandTarget == 0 || session.Process.HasExited
            || GetWindowThreadProcessId(session.CommandTarget, out uint process) == 0 || process != session.Process.Id) return 0;
        nint token = Marshal.StringToHGlobalUni(session.Token);
        try
        {
            var request = new CopyData { Kind = (nuint)action, Size = (uint)(session.Token.Length + 1) * 2, Text = token };
            return SendMessageTimeoutW(session.CommandTarget, 0x004A, receiver.Handle, ref request, 0x0003, 3000, out nint result) == 0
                ? 0 : (int)result;
        }
        finally { Marshal.FreeHGlobal(token); }
    }

    internal void AttachToWindow(Window window)
    {
        receiver = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        receiver?.AddHook(ReceiveEditorMessage);
    }

    internal string DraftPath(MachineProfile profile, ProgramDocument program)
    {
        // The same source on two machines or a freshly posted revision needs its own draft.
        string identity = $"{profile.Id:D}\n{profile.Connection}\n{profile.Program.EncodingName}\n{Path.GetFullPath(program.Path).ToUpperInvariant()}\n{program.Inspection.Sha256}";
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return Path.Combine(directory, "Drafts", key, Path.GetFileName(program.Path));
    }

    internal bool HasPendingSave(MachineProfile profile, ProgramDocument program) =>
        sessions.TryGetValue(DraftPath(profile, program), out var session) && session.PendingSave;

    internal Session? FindSession(MachineProfile profile, ProgramDocument program) =>
        sessions.GetValueOrDefault(DraftPath(profile, program));

    internal void MarkApplied(Session session, string text)
    {
        session.PendingSave = false;
        session.TransferText = text;
    }

    internal static bool SameText(string first, string second) =>
        first == second || first.Replace("\r\n", "\n").Replace('\r', '\n') == second.Replace("\r\n", "\n").Replace('\r', '\n');

    internal bool UpdateDraftFromTransfer(Session session, string text)
    {
        if (SameText(session.TransferText, text)) return true;
        if (session.PendingSave || receiver == null || session.CommandTarget == 0
            || GetWindowThreadProcessId(session.CommandTarget, out uint process) == 0 || process != session.Process.Id) return false;

        byte[] bytes = Encoding.UTF8.GetBytes(text + "\0");
        var buffer = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var request = new CopyData { Kind = 0x4F430107, Size = (uint)bytes.Length, Text = buffer.AddrOfPinnedObject() };
            if (SendMessageTimeoutW(session.CommandTarget, 0x004A, receiver.Handle, ref request, 0x0003, 1500, out nint result) == 0 || result != 1)
                return false;
            session.TransferText = text;
            session.PendingSave = false;
            return true;
        }
        finally { buffer.Free(); }
    }

    internal async Task<Session> OpenAsync(MachineItem machine, ProgramDocument program, string draft)
    {
        var profile = machine.Profile;
        string path = DraftPath(profile, program);
        if (sessions.TryGetValue(path, out var existing))
        {
            if (!existing.Process.HasExited) return existing;
            sessions.Remove(path);
            existing.Process.Dispose();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        bool newDraft = !File.Exists(path);
        if (newDraft)
        {
            // Publish a complete working copy, and keep any edits already saved to it.
            string pending = path + ".new-" + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllTextAsync(pending, draft, DraftEncoding);
                File.Move(pending, path, overwrite: false);
            }
            finally { File.Delete(pending); }
        }
        string settings = Path.Combine(directory, "Settings");
        InstallLanguage(settings);
        if (sessions.Values.All(session => session.Process.HasExited)) ConfigureSettings(settings);
        string token = Guid.NewGuid().ToString("N");
        var start = new ProcessStartInfo(Executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(Executable)!
        };
        start.ArgumentList.Add("-multiInst");
        start.ArgumentList.Add("-nosession");
        start.ArgumentList.Add("-settingsDir=" + settings);
        start.ArgumentList.Add("-titleAdd=OpenCNC Link program editor");
        start.ArgumentList.Add("-udl=OpenCNC-G-Code");
        start.ArgumentList.Add(path);
        start.Environment["OPENCNC_EDITOR_RECEIVER"] = (receiver?.Handle ?? 0).ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);
        start.Environment["OPENCNC_EDITOR_TOKEN"] = token;
        start.Environment["OPENCNC_EDITOR_DRAFT"] = path;
        start.Environment["OPENCNC_EDITOR_SETTINGS"] = settings;
        start.Environment["OPENCNC_EDITOR_DARK"] = Theme.Current == "dark" ? "1" : "0";
        var session = new Session(machine, profile, program, path, token, Process.Start(start) ?? throw new IOException("Notepad++ could not start."))
            { TransferText = newDraft ? draft : program.Text };
        sessions.Add(path, session);
        return session;
    }

    internal static async Task<nint> WaitForWindowAsync(Session session)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            while (!session.Process.HasExited && session.Window == 0) await Task.Delay(35, timeout.Token);
        }
        catch (OperationCanceledException) { /* Prefer the standalone editor if its panel could not load. */ }
        if (session.Window != 0) return session.Window;
        session.Process.Refresh();
        return session.Process.HasExited ? 0 : session.Process.MainWindowHandle;
    }

    private nint ReceiveEditorMessage(nint window, int message, nint sender, nint data, ref bool handled)
    {
        if (message != 0x004A || data == 0) return 0; // WM_COPYDATA
        var request = Marshal.PtrToStructure<CopyData>(data);
        // The worker is x64. Its payload contains a window handle and a 33-character UTF-16 token, padded to 80 bytes.
        if (request.Kind is < 0x4F430101 or > 0x4F430106 || request.Size != 80 || request.Text == 0) return 0;
        handled = true;
        GetWindowThreadProcessId(sender, out uint senderId);
        string? token = Marshal.PtrToStringUni(request.Text + IntPtr.Size, 32);
        var session = sessions.Values.FirstOrDefault(candidate => candidate.Process.Id == senderId && candidate.Token == token);
        if (session == null) return 0;
        session.Window = sender;
        nint target = Marshal.ReadIntPtr(request.Text);
        if (target != 0 && GetWindowThreadProcessId(target, out uint targetId) != 0 && targetId == senderId)
            session.CommandTarget = target;
        if (request.Kind == 0x4F430101)
            PostToEditor(session, EditorCommand, (nint)Command.Theme, Theme.Current == "dark" ? 1 : 0);
        if (request.Kind == 0x4F430104)
            _ = receiver!.Dispatcher.BeginInvoke(() => ColorsRequested?.Invoke());
        else if (request.Kind is 0x4F430105 or 0x4F430106)
        {
            string error = request.Kind == 0x4F430105 ? "Select the linked program tab to accept edits." : "The editor could not save the draft.";
            _ = receiver!.Dispatcher.BeginInvoke(() => AcceptFailed?.Invoke(session, error));
        }
        else if (request.Kind != 0x4F430101)
        {
            session.PendingSave = true;
            bool accept = request.Kind == 0x4F430103;
            long revision = ++session.Revision;
            _ = receiver!.Dispatcher.BeginInvoke(() => DraftChanged?.Invoke(session, accept, revision));
        }
        return 1;
    }

    private enum Command { Accept = 1, Menu, Theme }

    internal bool RequestAccept(Session session) => PostToEditor(session, EditorCommand, (nint)Command.Accept, 0);

    internal void RequestMenu(Session session, int menuIndex, Point origin)
    {
        long coordinates = (uint)(int)origin.X | ((long)(int)origin.Y << 32);
        PostToEditor(session, EditorCommand, (nint)((menuIndex << 16) | (int)Command.Menu), (nint)coordinates);
    }

    internal void UpdateTheme(bool dark)
    {
        foreach (var session in sessions.Values)
            PostToEditor(session, EditorCommand, (nint)Command.Theme, dark ? 1 : 0);
    }

    private static bool PostToEditor(Session session, uint message, nint kind, nint value) =>
        message != 0 && session.CommandTarget != 0 && !session.Process.HasExited
        && GetWindowThreadProcessId(session.CommandTarget, out uint targetId) != 0 && targetId == session.Process.Id
        && PostMessageW(session.CommandTarget, message, kind, value);

    internal void UpdateColors(EditorPalette light, EditorPalette dark)
    {
        if (!IsAvailable) return;
        string settings = Path.Combine(directory, "Settings");
        Directory.CreateDirectory(settings);
        bool changed = WritePalette(Path.Combine(settings, "OpenCncLight.palette"), light);
        changed |= WritePalette(Path.Combine(settings, "OpenCncDark.palette"), dark);
        if (changed)
            foreach (var session in sessions.Values)
                PostToEditor(session, PaletteChanged, 0, 0);
    }

    private static bool WritePalette(string path, EditorPalette palette)
    {
        string content = string.Join('\n', palette.NativeColorEntries()) + "\n";
        if (File.Exists(path) && File.ReadAllText(path) == content) return false;
        string temporary = path + ".new";
        try
        {
            File.WriteAllText(temporary, content, Encoding.ASCII);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
        return true;
    }

    private static void ConfigureSettings(string settings)
    {
        string path = Path.Combine(settings, "config.xml");
        var config = File.Exists(path) ? XDocument.Load(path) : new XDocument(new XElement("NotepadPlus"));
        var root = config.Element("NotepadPlus") ?? throw new InvalidDataException("The Notepad++ settings file is invalid.");
        var controls = root.Element("GUIConfigs");
        if (controls == null) { controls = new XElement("GUIConfigs"); root.Add(controls); }
        XElement Setting(string name)
        {
            var setting = controls.Elements("GUIConfig").FirstOrDefault(element => (string?)element.Attribute("name") == name);
            if (setting != null) return setting;
            setting = new XElement("GUIConfig", new XAttribute("name", name));
            controls.Add(setting);
            return setting;
        }
        Setting("DarkMode").SetAttributeValue("enable", Theme.Current == "dark" ? "yes" : "no");
        Setting("DarkMode").SetAttributeValue("enableWindowsMode", "no");
        string temporary = path + ".new";
        try
        {
            config.Save(temporary);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static void InstallLanguage(string settings)
    {
        string languages = Path.Combine(settings, "userDefineLangs");
        Directory.CreateDirectory(languages);
        string language = Path.Combine(languages, "OpenCNC-G-Code.xml");
        if (File.Exists(language)) return;
        using var source = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/NotepadPlusPlusGCode.xml")).Stream;
        using var target = new FileStream(language, FileMode.CreateNew, FileAccess.Write);
        source.CopyTo(target);
    }

    internal static async Task<string> ReadDraftAsync(string path)
    {
        const int maxDraftBytes = ProgramDocument.MaxEditableBytes * 4 + 3;
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
        if (file.Length > maxDraftBytes) throw new InvalidDataException("The saved draft is too large to use for transfer.");
        var bytes = new byte[(int)file.Length];
        await file.ReadExactlyAsync(bytes);
        int offset = bytes.AsSpan().StartsWith(DraftEncoding.Preamble) ? DraftEncoding.Preamble.Length : 0;
        try { return DraftEncoding.GetString(bytes, offset, bytes.Length - offset); }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("Save the draft in Notepad++ with UTF-8 encoding, then try again.", ex);
        }
    }

    public void Dispose()
    {
        receiver?.RemoveHook(ReceiveEditorMessage);
        foreach (var session in sessions.Values)
        {
            if (session.Parked && session.Window != 0 && !session.Process.HasExited)
                PostMessageW(session.Window, 0x0010, 0, 0); // WM_CLOSE permits the editor's regular save prompt.
            session.Process.Dispose();
        }
        sessions.Clear();
    }

    [StructLayout(LayoutKind.Sequential)] private struct CopyData { internal nuint Kind; internal uint Size; internal nint Text; }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint SendMessageTimeoutW(nint window, uint message, nint sender, ref CopyData data,
        uint flags, uint timeout, out nint result);
}
