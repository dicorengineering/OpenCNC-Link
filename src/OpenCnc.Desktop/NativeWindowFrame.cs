using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace OpenCnc.Desktop;

internal static class NativeWindowFrame
{
    public static bool SupportsThemeColors => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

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
}
