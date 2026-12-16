using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

public sealed class GCodeEditor : TextEditor
{
    private readonly GCodeColorizer colorizer = new();
    private bool synchronizingText;
    public bool TrackProgramText { get; set; } = true;

    public static readonly DependencyProperty ProgramTextProperty = DependencyProperty.Register(nameof(ProgramText), typeof(string),
        typeof(GCodeEditor), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, ApplyProgramText));

    public static readonly DependencyProperty PaletteProperty = DependencyProperty.Register(nameof(Palette), typeof(EditorPalette),
        typeof(GCodeEditor), new FrameworkPropertyMetadata(null, ApplyPalette));

    public string ProgramText
    {
        get => (string)GetValue(ProgramTextProperty);
        set => SetValue(ProgramTextProperty, value);
    }

    public EditorPalette? Palette
    {
        get => (EditorPalette?)GetValue(PaletteProperty);
        set => SetValue(PaletteProperty, value);
    }

    public GCodeEditor()
    {
        TextArea.TextView.LineTransformers.Add(colorizer);
        TextArea.SetResourceReference(TextArea.SelectionBrushProperty, "Accent");
        TextArea.SetResourceReference(TextArea.SelectionForegroundProperty, "AccentText");
        Options.EnableTextDragDrop = false;
        TextChanged += (_, _) =>
        {
            if (!TrackProgramText || synchronizingText) return;
            synchronizingText = true;
            try { SetCurrentValue(ProgramTextProperty, Text); }
            finally { synchronizingText = false; }
        };
        TextArea.TextEntering += (_, e) =>
        {
            if (WouldExceedEditLimit(e.Text.Length)) e.Handled = true;
        };
        DataObject.AddPastingHandler(TextArea, (_, e) =>
        {
            if (e.DataObject.GetData(DataFormats.UnicodeText) is string text && WouldExceedEditLimit(text.Length))
                e.CancelCommand();
        });
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        ApplyGutter();
        if (GetTemplateChild("PART_ScrollViewer") is ScrollViewer viewer)
        {
            var corner = new SolidColorBrush();
            BindingOperations.SetBinding(corner, SolidColorBrush.ColorProperty, new Binding("Background.Color") { Source = this });
            viewer.Resources[SystemColors.ControlBrushKey] = corner;
        }
    }

    private bool WouldExceedEditLimit(int added) =>
        (long)Document.TextLength - SelectionLength + added > ProgramDocument.MaxEditableBytes;

    private static void ApplyProgramText(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var editor = (GCodeEditor)target;
        string text = (string?)e.NewValue ?? "";
        if (editor.synchronizingText || editor.Text == text) return;
        editor.synchronizingText = true;
        try { editor.Text = text; }
        finally { editor.synchronizingText = false; }
    }

    private static void ApplyPalette(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not EditorPalette palette) return;
        var editor = (GCodeEditor)target;
        editor.colorizer.Palette = palette;
        editor.Foreground = palette.ForGroup("Text").Foreground;
        if (palette.PreviewBackground == null) editor.ClearValue(BackgroundProperty);
        else editor.Background = palette.PreviewBackground;
        editor.TextArea.Caret.CaretBrush = editor.Foreground;
        editor.TextArea.TextView.CurrentLineBackground = palette.ActiveLineBrush(editor.Background);
        editor.TextArea.TextView.CurrentLineBorder = null;
        editor.ApplyGutter();
        editor.TextArea.TextView.Redraw();
    }

    private void ApplyGutter()
    {
        var numbers = TextArea.LeftMargins.OfType<LineNumberMargin>().FirstOrDefault();
        if (numbers == null) return;
        if (numbers is not EditorGutter gutter)
        {
            gutter = new EditorGutter { Margin = new Thickness(0, 0, 2, 0) };
            gutter.SetBinding(ForegroundProperty, new Binding(nameof(LineNumbersForeground)) { Source = this });
            int index = TextArea.LeftMargins.IndexOf(numbers);
            TextArea.LeftMargins.RemoveAt(index);
            TextArea.LeftMargins.Insert(index, gutter);
        }
        if (Palette?.GutterText is { } text) LineNumbersForeground = text;
        else ClearValue(LineNumbersForegroundProperty);
        gutter.Fill = Palette?.GutterBackground;
        gutter.InvalidateVisual();
    }

    private sealed class EditorGutter : LineNumberMargin
    {
        internal Brush? Fill { get; set; }

        protected override Size MeasureOverride(Size availableSize)
        {
            var size = base.MeasureOverride(availableSize);
            // Keep code aligned between files, with room to grow beyond five digits.
            double fiveDigits = new FormattedText("99999", System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface(TextBlock.GetFontFamily(this), FontStyles.Normal,
                    FontWeights.Normal, FontStretches.Normal), TextBlock.GetFontSize(this), Brushes.Black,
                VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
            return new Size(Math.Max(size.Width, Math.Ceiling(fiveDigits)), size.Height);
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (Fill != null) drawingContext.DrawRectangle(Fill, null, new Rect(RenderSize));
            base.OnRender(drawingContext);
        }
    }
}
