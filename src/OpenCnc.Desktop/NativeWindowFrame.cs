using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace OpenCnc.Desktop;

internal static class NativeWindowFrame
{
    public static bool SupportsThemeColors => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    public static void RespectMonitorWorkArea(Window window)
    {
        if (PresentationSource.FromVisual(window) is HwndSource source) source.AddHook(WorkAreaHook);
    }

    private static nint WorkAreaHook(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x0024) return 0; // WM_GETMINMAXINFO
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        nint monitor = MonitorFromWindow(window, 2); // MONITOR_DEFAULTTONEAREST
        if (monitor == 0 || !GetMonitorInfo(monitor, ref info)) return 0;
        var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        limits.MaxPosition = new NativePoint(info.Work.Left - info.Monitor.Left, info.Work.Top - info.Monitor.Top);
        limits.MaxSize = new NativePoint(info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        Marshal.StructureToPtr(limits, lParam, false);
        handled = true;
        return 0;
    }

    public static void Apply(Window window, bool dark)
    {
        if (!SupportsThemeColors) return;
        nint hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        const int immersiveDarkMode = 20, borderColor = 34, captionColor = 35, captionTextColor = 36;
        Set(hwnd, immersiveDarkMode, dark ? 1u : 0u);
        Set(hwnd, borderColor, ThemeColor("Line"));
        Set(hwnd, captionColor, ThemeColor("Surface"));
        Set(hwnd, captionTextColor, ThemeColor("Text"));
    }

    private static uint ThemeColor(string name)
    {
        if (SystemParameters.HighContrast) return uint.MaxValue;
        var color = ((SolidColorBrush)Application.Current.Resources[name]).Color;
        return (uint)(color.R | (color.G << 8) | (color.B << 16));
    }

    private static void Set(nint window, int attribute, uint value) => DwmSetWindowAttribute(window, attribute, ref value, sizeof(uint));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref uint value, int size);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativePoint(int x, int y) { public readonly int X = x, Y = y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
}
