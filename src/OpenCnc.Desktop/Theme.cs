using System.Windows;
using System.Windows.Media;
namespace OpenCnc.Desktop;
public static class Theme
{
    public static string Current { get; private set; } = "dark";
    public static event EventHandler? Changed;
    public static void Apply(string theme)
    {
        Current = theme; bool dark = theme == "dark";
        Application.Current.Resources["ThemeSwitchLabel"] = dark ? "Switch to light mode" : "Switch to dark mode";
        Application.Current.Resources["ThemeSwitchGlyph"] = dark ? "\uE706" : "\uE708";
        void Set(string key, string value) => Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        Set("Background", dark ? "#10151D" : "#F2F5F8"); Set("Surface", dark ? "#19212C" : "#FFFFFF"); Set("SurfaceRaised", dark ? "#222D3B" : "#EAF0F5");
        Set("Text", dark ? "#EDF3F8" : "#142333"); Set("Muted", dark ? "#A4B3C4" : "#526477"); Set("Line", dark ? "#314052" : "#CDD7E2");
        Set("Accent", dark ? "#5ED4C4" : "#007C72"); Set("AccentText", dark ? "#092A28" : "#FFFFFF"); Set("Warning", dark ? "#E9BE76" : "#875500");
        Set("Connected", dark ? "#5CDC98" : "#14824C"); Set("Disconnected", dark ? "#FF7884" : "#C03948");
        Set("ConnectionActionText", dark ? "#10191D" : "#FFFFFF");
        Set("DripFeedBackground", dark ? "#F5C85A" : "#FFDB70"); Set("DripFeedBorder", dark ? "#F5C85A" : "#C18E15");
        Set("NoticeBackground", dark ? "#533D15" : "#FFF0B7"); Set("NoticeText", dark ? "#FFF2C4" : "#493400");
        foreach (Window window in Application.Current.Windows) NativeWindowFrame.Apply(window, dark);
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
