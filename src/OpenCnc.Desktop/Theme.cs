using System.Windows;
using System.Windows.Media;
namespace OpenCnc.Desktop;
public static class Theme
{
    public static string Current { get; private set; } = "dark";
    public static void Apply(string theme)
    {
        Current = theme; bool dark = theme == "dark";
        void Set(string key, string value) => Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        Set("Background", dark ? "#10151D" : "#F2F5F8"); Set("Surface", dark ? "#19212C" : "#FFFFFF"); Set("SurfaceRaised", dark ? "#222D3B" : "#EAF0F5");
        Set("Text", dark ? "#EDF3F8" : "#142333"); Set("Muted", dark ? "#A4B3C4" : "#526477"); Set("Line", dark ? "#314052" : "#CDD7E2");
        Set("Accent", dark ? "#5ED4C4" : "#007C72"); Set("AccentText", dark ? "#092A28" : "#FFFFFF"); Set("Warning", dark ? "#E9BE76" : "#875500");
        if (Application.Current.MainWindow is { } mainWindow) NativeWindowFrame.Apply(mainWindow, dark);
    }
}
