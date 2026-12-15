using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace OpenCnc.Desktop;

internal sealed class EditorBookmarkMargin : AbstractMargin
{
    private HashSet<int> lines = [];

    public void ShowLines(IEnumerable<int> marked)
    {
        lines = marked.ToHashSet();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(13, 0);

    protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
    {
        base.OnTextViewChanged(oldTextView, newTextView);
        if (oldTextView != null)
        {
            oldTextView.VisualLinesChanged -= OnViewChanged;
            oldTextView.ScrollOffsetChanged -= OnViewChanged;
        }
        if (newTextView != null)
        {
            newTextView.VisualLinesChanged += OnViewChanged;
            newTextView.ScrollOffsetChanged += OnViewChanged;
        }
    }

    private void OnViewChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (lines.Count == 0 || TextView is not { VisualLinesValid: true } view || TryFindResource("Accent") is not Brush ink) return;
        foreach (var line in view.VisualLines)
        {
            if (!lines.Contains(line.FirstDocumentLine.LineNumber)) continue;
            double center = line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.LineMiddle) - view.VerticalOffset;
            drawingContext.DrawEllipse(ink, null, new Point(7, center), 3.5, 3.5);
        }
    }
}
