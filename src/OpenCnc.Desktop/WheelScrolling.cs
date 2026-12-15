using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace OpenCnc.Desktop;

internal static class WheelScrolling
{
    private const double PixelsPerNotch = 34;

    public static void Register() => EventManager.RegisterClassHandler(typeof(ScrollViewer),
        UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(Scroll));

    private static void Scroll(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0 || sender is not ScrollViewer viewer || !CanScroll(viewer)) return;

        // The preview event visits the outer viewer first. Let the innermost scrollable
        // viewer handle the wheel even when its offset is already at an edge.
        for (var element = e.OriginalSource as DependencyObject; element != null && element != viewer; element = ParentOf(element))
        {
            if (element is ScrollViewer inner && CanScroll(inner)) return;
        }

        double offset = viewer.VerticalOffset - e.Delta * PixelsPerNotch / Mouse.MouseWheelDeltaForOneLine;
        viewer.ScrollToVerticalOffset(Math.Clamp(offset, 0, viewer.ScrollableHeight));
        e.Handled = true;
    }

    private static bool CanScroll(ScrollViewer viewer) =>
        viewer.ScrollableHeight > 0 && viewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled;

    private static DependencyObject? ParentOf(DependencyObject element) => element switch
    {
        Visual or Visual3D => VisualTreeHelper.GetParent(element),
        FrameworkContentElement content => content.Parent,
        ContentElement content => ContentOperations.GetParent(content),
        _ => null
    };
}
