using System.Runtime.InteropServices;
using System.Text;

namespace OpenCnc.Infrastructure;

public sealed record FocasDirectoryEntry(string Name, string FullPath, bool IsDirectory, long? Size, string Comment, bool CanOpen)
{
    public string Kind => IsDirectory ? "Folder" : CanOpen ? "Program" : "Restricted / other";
}

public sealed record FocasProgramPreview(string Text, bool Truncated);

public sealed partial class FocasProgramTransfer
{
    public const string MemoryRoot = "//CNC_MEM/";
    private const int DirectoryPathLimit = 210;
    private const int ProgramPathLimit = 240;
    private const int PreviewBytes = 32 * 1024;
    private const int DirectoryPageSize = 16;

    public async Task<IReadOnlyList<FocasDirectoryEntry>> ListMemoryAsync(string folder, CancellationToken token)
    {
        ValidateMemoryPath(folder, true);
        IReadOnlyList<FocasDirectoryEntry> entries = [];
        await RunAsync(session => entries = ReadDirectory(RequireFolders(session), folder, token), token);
        return entries;
    }

    public async Task<FocasProgramPreview> PreviewMemoryProgramAsync(FocasDirectoryEntry entry, CancellationToken token)
    {
        RequireReadableProgram(entry);
        using var output = new MemoryStream();
        bool partial = false;
        await RunAsync(session => partial = ReadFolderProgram(RequireFolders(session), entry.FullPath, output, true, token), token);
        token.ThrowIfCancellationRequested();
        byte[] bytes = output.ToArray();
        if (!partial && TryProgramNumber(entry.Name) is int number && ValidateProgram(bytes) != number)
            throw new IOException("FOCAS returned a different O-number for the selected program.");
        return new(Encoding.ASCII.GetString(bytes), partial);
    }

    public Task DownloadMemoryProgramAsync(FocasDirectoryEntry entry, string destination, CancellationToken token)
    {
        RequireReadableProgram(entry);
        return SaveProgramAsync(destination, TryProgramNumber(entry.Name), token,
            (session, output) => ReadFolderProgram(RequireFolders(session), entry.FullPath, output, false, token));
    }

    public Task UploadToMemoryFolderAsync(string source, string folder, CancellationToken token, Action? beforeWrite = null)
    {
        ValidateMemoryPath(folder, true);
        return UploadProgramAsync(source, folder, token, beforeWrite);
    }

    private bool ReadFolderProgram(IFocasProgramFolderSession session, string path, Stream output, bool preview, CancellationToken token)
    {
        Check(session.StartFolderRead(path), "request the selected memory program");
        return ReadProgram(session.ReadFolderProgram, session.EndFolderRead, output, preview ? PreviewBytes : MaxProgramBytes, preview, token);
    }

    private static IReadOnlyList<FocasDirectoryEntry> ReadDirectory(IFocasProgramFolderSession session, string folder, CancellationToken token)
    {
        Check(session.CountDirectory(folder, out int total), "count entries in " + folder);
        if (total is < 0 or > short.MaxValue) throw new IOException("FOCAS returned an invalid directory size.");
        var entries = new List<FocasDirectoryEntry>(total);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int offset = 0; offset < total;)
        {
            token.ThrowIfCancellationRequested();
            int capacity = Math.Min(total - offset, DirectoryPageSize);
            Check(session.ReadDirectory(folder, (short)offset, (short)capacity, out var page), "read entries in " + folder);
            if (page.Length == 0 || page.Length > capacity) throw new IOException("The CNC directory changed during listing. Refresh the directory.");
            foreach (var item in page)
            {
                if (item.Kind is not (0 or 1) || string.IsNullOrWhiteSpace(item.Name) || !names.Add(item.Name))
                    throw new IOException("FOCAS returned inconsistent directory entries. Refresh the directory.");
                bool directory = item.Kind == 0;
                string path = folder + item.Name + (directory ? "/" : "");
                bool canOpen = IsPathSegment(item.Name) && (item.Attributes & (directory ? 2u : 14u)) == 0
                    && path.Length <= (directory ? DirectoryPathLimit : ProgramPathLimit);
                entries.Add(new(item.Name, path, directory, directory ? null : item.Size, item.Comment, canOpen));
            }
            offset += page.Length;
        }
        return entries.OrderByDescending(entry => entry.IsDirectory).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static IFocasProgramFolderSession RequireFolders(IFocasProgramSession session) => session as IFocasProgramFolderSession
        ?? throw new NotSupportedException("This FOCAS2 session does not support browsing CNC memory folders.");

    private static void RequireReadableProgram(FocasDirectoryEntry entry)
    {
        if (entry.IsDirectory || !entry.CanOpen) throw new ArgumentException("Select an accessible CNC program.");
        ValidateMemoryPath(entry.FullPath, false);
    }

    private static bool IsPathSegment(string value) => value.Length > 0 && value is not ("." or "..")
        && value.All(c => c is >= ' ' and <= '~' && c is not ('/' or '\\' or ':'));

    private static void ValidateMemoryPath(string path, bool folder)
    {
        if (!path.StartsWith(MemoryRoot, StringComparison.Ordinal) || path.EndsWith('/') != folder
            || path.Length > (folder ? DirectoryPathLimit : ProgramPathLimit))
            throw new ArgumentException("Choose a path inside CNC program memory.");
        if (folder && path == MemoryRoot) return;
        string relative = folder ? path[MemoryRoot.Length..^1] : path[MemoryRoot.Length..];
        if (!relative.Split('/').All(IsPathSegment)) throw new ArgumentException("The CNC program path contains an invalid name.");
    }

    private sealed partial class Session
    {
        private Transfer? folderRead, folderWrite;
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate short CountEntries(ushort handle, [In] byte[] folder, out DirectoryCount count);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate short ListEntries(ushort handle, ref short count, ref DirectoryRequest request, nint entries);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate short StartFileOperation(ushort handle, short kind, [MarshalAs(UnmanagedType.LPStr)] string path);

        [StructLayout(LayoutKind.Sequential)]
        private struct DirectoryCount { public short Folders, Files; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DirectoryRequest
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 212)] public string Path;
            public short Index, SizeKind, Type, Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DirectoryResult
        {
            public short Kind, Year, Month, Day, Hour, Minute, Second, Reserved;
            public int Reserved2, Size;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 36)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 52)] public string Comment;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 12)] public string ProcessTime;
        }

        private T FolderExport<T>(string name) where T : Delegate
        {
            if (!NativeLibrary.TryGetExport(module, name, out nint entry))
                throw new NotSupportedException($"This FOCAS2 runtime does not expose {name}. Ask FANUC for a runtime that supports this control's CNC memory folders.");
            return Marshal.GetDelegateForFunctionPointer<T>(entry);
        }

        public short CountDirectory(string folder, out int total)
        {
            var path = new byte[212];
            Encoding.ASCII.GetBytes(folder, path);
            short result = FolderExport<CountEntries>("cnc_rdpdf_subdirn")(handle, path, out var count);
            total = count.Folders < 0 || count.Files < 0 ? -1 : count.Folders + count.Files;
            return result;
        }

        public short ReadDirectory(string folder, short offset, short capacity, out FocasFolderItem[] page)
        {
            var request = new DirectoryRequest { Path = folder, Index = offset, SizeKind = 1, Type = 1 };
            int stride = Marshal.SizeOf<DirectoryResult>();
            nint buffer = Marshal.AllocHGlobal(capacity * stride);
            try
            {
                short count = capacity;
                short result = FolderExport<ListEntries>("cnc_rdpdf_alldir")(handle, ref count, ref request, buffer);
                page = [];
                if (result != 0) return result;
                if (count < 0 || count > capacity) throw new IOException("FOCAS returned an invalid directory page.");
                page = new FocasFolderItem[count];
                for (int i = 0; i < page.Length; i++)
                {
                    var item = Marshal.PtrToStructure<DirectoryResult>(buffer + i * stride);
                    page[i] = new(item.Kind, item.Size, item.Attributes, item.Name, item.Comment.Trim());
                }
                return result;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public short StartFolderRead(string path) => FolderExport<StartFileOperation>("cnc_upstart4")(handle, 0, path);
        public short ReadFolderProgram(ref int count, byte[] bytes) => (folderRead ??= FolderExport<Transfer>("cnc_upload4"))(handle, ref count, bytes);
        public short EndFolderRead() => FolderExport<End>("cnc_upend4")(handle);
        public short StartFolderWrite(string folder) => FolderExport<StartFileOperation>("cnc_dwnstart4")(handle, 0, folder);
        public short WriteFolderProgram(ref int count, byte[] bytes) => (folderWrite ??= FolderExport<Transfer>("cnc_download4"))(handle, ref count, bytes);
        public short EndFolderWrite() => FolderExport<End>("cnc_dwnend4")(handle);
    }
}

internal sealed record FocasFolderItem(short Kind, int Size, uint Attributes, string Name, string Comment);

internal interface IFocasProgramFolderSession
{
    short CountDirectory(string folder, out int total);
    short ReadDirectory(string folder, short offset, short capacity, out FocasFolderItem[] page);
    short StartFolderRead(string path);
    short ReadFolderProgram(ref int count, byte[] bytes);
    short EndFolderRead();
    short StartFolderWrite(string folder);
    short WriteFolderProgram(ref int count, byte[] bytes);
    short EndFolderWrite();
}
