using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace OpenCnc.Desktop;

public partial class EditorColorPicker : Window
{
    private bool updating = true;
    private bool sampling;
    private double hue, saturation, value;
    private Color beforeSampling;
    private readonly DispatcherTimer sampleTimer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    internal Color SelectedColor { get; private set; }

    internal EditorColorPicker(Window owner, Color color)
    {
        InitializeComponent();
        Owner = owner;
        FromRgb(color);
        ColorField.SizeChanged += (_, _) => Render();
        sampleTimer.Tick += (_, _) =>
        {
            if (ReadScreenColor() is { } pixel && SelectedColor != pixel) FromRgb(pixel);
        };
        LostMouseCapture += (_, e) => { if (ReferenceEquals(e.Source, this) && sampling) StopEyedropper(keepSample: false); };
        Closed += (_, _) => StopEyedropper(keepSample: true);
        NativeWindowFrame.ConfigureDialog(this);
    }

    private void FromRgb(Color color)
    {
        double red = color.R / 255d, green = color.G / 255d, blue = color.B / 255d;
        value = Math.Max(red, Math.Max(green, blue));
        double delta = value - Math.Min(red, Math.Min(green, blue));
        if (delta > 0)
        {
            hue = (value == red ? (green - blue) / delta : value == green ? (blue - red) / delta + 2 : (red - green) / delta + 4) * 60;
            if (hue < 0) hue += 360;
        }
        saturation = value == 0 ? 0 : delta / value;
        Render();
    }

    private static Color FromHsv(double hue, double saturation, double value)
    {
        double sector = (hue % 360) / 60;
        double chroma = value * saturation;
        double second = chroma * (1 - Math.Abs(sector % 2 - 1));
        var (r, g, b) = (int)sector switch
        {
            0 => (chroma, second, 0d), 1 => (second, chroma, 0d), 2 => (0d, chroma, second),
            3 => (0d, second, chroma), 4 => (second, 0d, chroma), _ => (chroma, 0d, second)
        };
        double offset = value - chroma;
        byte Channel(double component) => (byte)Math.Round(Math.Clamp(component + offset, 0, 1) * 255);
        return Color.FromRgb(Channel(r), Channel(g), Channel(b));
    }

    private void Render()
    {
        updating = true;
        SelectedColor = FromHsv(hue, saturation, value);
        HueSlider.Value = hue;
        Red.Value = SelectedColor.R;
        Green.Value = SelectedColor.G;
        Blue.Value = SelectedColor.B;
        HexValue.Text = EditorPalette.ToHex(SelectedColor);
        SelectedSwatch.Background = new SolidColorBrush(SelectedColor);
        ColorField.Background = new SolidColorBrush(FromHsv(hue, 1, 1));
        Canvas.SetLeft(Marker, Math.Clamp(saturation * ColorField.ActualWidth - Marker.Width / 2, 0, Math.Max(0, ColorField.ActualWidth - Marker.Width)));
        Canvas.SetTop(Marker, Math.Clamp((1 - value) * ColorField.ActualHeight - Marker.Height / 2, 0, Math.Max(0, ColorField.ActualHeight - Marker.Height)));
        updating = false;
    }

    private void ChangeHue(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating) return;
        hue = e.NewValue;
        Render();
    }

    private void ChangeRgb(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updating) FromRgb(Color.FromRgb((byte)Red.Value, (byte)Green.Value, (byte)Blue.Value));
    }

    private void SetField(Point point)
    {
        if (ColorField.ActualWidth == 0 || ColorField.ActualHeight == 0) return;
        saturation = Math.Clamp(point.X / ColorField.ActualWidth, 0, 1);
        value = 1 - Math.Clamp(point.Y / ColorField.ActualHeight, 0, 1);
        Render();
    }

    private void SelectField(object sender, MouseButtonEventArgs e)
    {
        ColorField.CaptureMouse();
        SetField(e.GetPosition(ColorField));
    }

    private void MoveField(object sender, MouseEventArgs e)
    {
        if (ColorField.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) SetField(e.GetPosition(ColorField));
    }

    private void ReleaseField(object sender, MouseButtonEventArgs e) => ColorField.ReleaseMouseCapture();

    private void BeginEyedropper(object sender, RoutedEventArgs e)
    {
        if (sampling) return;
        beforeSampling = SelectedColor;
        if (!Mouse.Capture(this, CaptureMode.Element)) return;
        sampling = true;
        Cursor = Cursors.Cross;
        ForceCursor = true;
        SampleStatus.Text = "Click a color on your screen. Esc cancels.";
        SampleStatus.Visibility = Visibility.Visible;
        sampleTimer.Start();
    }

    private void OnSampleClick(object sender, MouseButtonEventArgs e)
    {
        if (!sampling) return;
        e.Handled = true;
        if (ReadScreenColor() is not { } pixel)
        {
            SampleStatus.Text = "That pixel is unavailable. Choose another spot or press Esc.";
            return;
        }
        FromRgb(pixel);
        StopEyedropper(keepSample: true);
    }

    private void OnSampleCancel(object sender, MouseButtonEventArgs e)
    {
        if (!sampling) return;
        e.Handled = true;
        StopEyedropper(keepSample: false);
    }

    private void OnPickerKeyDown(object sender, KeyEventArgs e)
    {
        if (!sampling) return;
        if (e.Key == Key.Escape) StopEyedropper(keepSample: false);
        e.Handled = true;
    }

    private void StopEyedropper(bool keepSample)
    {
        if (!sampling) return;
        sampling = false;
        sampleTimer.Stop();
        if (ReferenceEquals(Mouse.Captured, this)) ReleaseMouseCapture();
        ForceCursor = false;
        Cursor = null;
        SampleStatus.Visibility = Visibility.Collapsed;
        if (!keepSample) FromRgb(beforeSampling);
    }

    private static Color? ReadScreenColor()
    {
        if (!GetPhysicalCursorPos(out var point)) return null;
        nint dc = GetDC(0);
        if (dc == 0) return null;
        try
        {
            uint rgb = GetPixel(dc, point.X, point.Y);
            return rgb == uint.MaxValue ? null : Color.FromRgb((byte)rgb, (byte)(rgb >> 8), (byte)(rgb >> 16));
        }
        finally { ReleaseDC(0, dc); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct ScreenPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out ScreenPoint point);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc, int x, int y);

    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
}
