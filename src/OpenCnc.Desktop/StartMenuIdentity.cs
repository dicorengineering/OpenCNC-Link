using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace OpenCnc.Desktop;

internal static class StartMenuIdentity
{
    private const string AppId = "DiCorEngineering.OpenCNCLink";
    private static readonly PropertyKey AppIdKey = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    public static void IdentifyProcess() => SetCurrentProcessExplicitAppUserModelID(AppId);

    // Invoked by the installer immediately after it creates the current user's shortcut.
    // This command exits before opening the application database or any machine connections.
    public static void IdentifyShortcut()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OpenCNC Link", "OpenCNC Link.lnk");
        if (!File.Exists(path)) throw new FileNotFoundException("The OpenCNC Link Start menu shortcut does not exist.", path);

        object link = new ShellLink();
        nint text = Marshal.StringToCoTaskMemUni(AppId);
        try
        {
            var file = (IPersistFile)link;
            file.Load(path, 2); // STGM_READWRITE
            var store = (IPropertyStore)link;
            var value = new PropertyValue { Type = (ushort)VarEnum.VT_LPWSTR, Pointer = text };
            store.SetValue(AppIdKey, value);
            store.Commit();
            file.Save(path, true);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
            Marshal.FinalReleaseComObject(link);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid format, uint property)
    {
        public readonly Guid Format = format;
        public readonly uint Property = property;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Pointer;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(in PropertyKey key, out PropertyValue value);
        void SetValue(in PropertyKey key, in PropertyValue value);
        void Commit();
    }
}
