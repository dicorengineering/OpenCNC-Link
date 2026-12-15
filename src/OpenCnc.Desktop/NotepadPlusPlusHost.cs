using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace OpenCnc.Desktop;

internal sealed class NotepadPlusPlusHost : HwndHost
{
    private const int WindowStyle = -16;
    private const int Child = 0x40000000;
    private const int Popup = unchecked((int)0x80000000);
    private const int Frame = 0x00CF0000;
    private const int Visible = 0x10000000;
    private const uint FrameChanged = 0x0020;
    private const uint NoActivate = 0x0010;
    private const uint NoZOrder = 0x0004;
    private nint container;
    private nint editor;
    private nint originalStyle;
    private WindowRect originalBounds;

    internal bool Dock(nint window)
    {
        if (editor == window) { ResizeEditor(); return true; }
        if (container == 0 || !IsWindow(window)) return false;
        Detach(show: true);
        if (IsIconic(window) || IsZoomed(window)) ShowWindowAsync(window, 9); // SW_RESTORE
        GetWindowRect(window, out originalBounds);
        originalStyle = GetWindowLongPtrW(window, WindowStyle);
        SetWindowLongPtrW(window, WindowStyle, (unchecked((int)originalStyle.ToInt64()) & ~(Popup | Frame)) | Child);
        SetParent(window, container);
        if (GetParent(window) != container)
        {
            SetWindowLongPtrW(window, WindowStyle, originalStyle);
            return false;
        }
        editor = window;
        ResizeEditor();
        ShowWindowAsync(editor, 5); // SW_SHOW
        return true;
    }

    internal void Detach(bool show)
    {
        nint window = editor;
        editor = 0;
        if (window == 0 || !IsWindow(window)) return;
        if (!show) Hide(window);
        SetParent(window, 0);
        var restored = show ? originalStyle : (nint)(unchecked((int)originalStyle.ToInt64()) & ~Visible);
        SetWindowLongPtrW(window, WindowStyle, restored);
        SetWindowPos(window, 0, originalBounds.Left, originalBounds.Top,
            originalBounds.Right - originalBounds.Left, originalBounds.Bottom - originalBounds.Top,
            FrameChanged | NoActivate | NoZOrder);
        if (show) BringForward(window);
    }

    internal static void Hide(nint window)
    {
        const uint hideWithoutMoving = 0x0083; // SWP_HIDEWINDOW | SWP_NOSIZE | SWP_NOMOVE
        if (window != 0) SetWindowPos(window, 0, 0, 0, 0, 0, hideWithoutMoving | NoActivate | NoZOrder);
    }

    internal static void BringForward(nint window)
    {
        if (window == 0 || !IsWindow(window)) return;
        ShowWindowAsync(window, IsIconic(window) ? 9 : 5);
        SetForegroundWindow(window);
    }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        container = CreateWindowExW(0, "STATIC", "", Child | Visible | 0x02000000,
            0, 0, 0, 0, parent.Handle, 0, 0, 0);
        return new HandleRef(this, container);
    }

    protected override void DestroyWindowCore(HandleRef window)
    {
        Detach(show: true);
        DestroyWindow(window.Handle);
        container = 0;
    }

    protected override void OnWindowPositionChanged(Rect bounds)
    {
        base.OnWindowPositionChanged(bounds);
        ResizeEditor();
    }

    private void ResizeEditor()
    {
        if (editor != 0 && GetClientRect(container, out var bounds))
            SetWindowPos(editor, 0, 0, 0, bounds.Right, bounds.Bottom, FrameChanged | NoActivate | NoZOrder);
    }

    [StructLayout(LayoutKind.Sequential)] private struct WindowRect { internal int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(int extendedStyle, string type, string caption,
        int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out WindowRect bounds);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out WindowRect bounds);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern nint SetParent(nint child, nint parent);
    [DllImport("user32.dll")] private static extern nint GetParent(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx, int cy, uint flags);
}
