using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;

namespace OpenCnc.Desktop;

internal static class NativeWindowFrame
{
    private static bool SupportsThemeColors => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    public static void ConfigureDialog(Window window)
    {
        Configure(window);
        window.Loaded += FadeInDialog;
    }

    private static void FadeInDialog(object sender, RoutedEventArgs args)
    {
        var window = (Window)sender;
        window.Loaded -= FadeInDialog;
        if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast || window.Content is not UIElement content) return;

        // Animate the client area before its first paint without delaying modal focus or changing the native frame.
        content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
        {
            From = 0,
            Duration = TimeSpan.FromMilliseconds(160),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    public static void Configure(Window window)
    {
        window.Icon ??= Application.Current.MainWindow?.Icon;
        if (SupportsThemeColors)
        {
            window.SourceInitialized += (_, _) => Apply(window, Theme.Current == "dark");
            return;
        }
        if (SystemParameters.HighContrast || window.Content is not UIElement content) return;

        const double captionHeight = 34;
        bool canMaximize = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        var resizeBorder = canMaximize ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        window.WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = Math.Max(0, captionHeight - resizeBorder.Top),
            ResizeBorderThickness = resizeBorder,
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });

        window.Content = null;
        var caption = new ThemedWindowCaption(window, canMaximize) { Height = captionHeight };
        var layout = new DockPanel();
        DockPanel.SetDock(caption, Dock.Top);
        layout.Children.Add(caption);
        layout.Children.Add(content);
        var frame = new Border { Child = layout, BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        window.Content = frame;

        if (canMaximize)
        {
            window.StateChanged += (_, _) =>
                frame.BorderThickness = new Thickness(window.WindowState == WindowState.Maximized ? 0 : 1);
            window.SourceInitialized += (_, _) =>
            {
                if (PresentationSource.FromVisual(window) is HwndSource source) source.AddHook(WorkAreaHook);
            };
        }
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
        Set(hwnd, immersiveDarkMode, dark && !SystemParameters.HighContrast ? 1u : 0u);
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
