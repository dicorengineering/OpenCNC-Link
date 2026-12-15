using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

internal sealed partial class GCodeColorizer : DocumentColorizingTransformer
{
    private const int MaxColoredCharactersPerLine = 8192;
    private static readonly HashSet<string> HeidenhainWords = new(StringComparer.Ordinal) { "BEGIN", "END", "PGM", "TOOL", "CALL", "CYCL", "DEF", "BLK", "FORM" };
    internal EditorPalette Palette { get; set; } = new(dark: true);

    protected override void ColorizeLine(DocumentLine line)
    {
        if (line.Length == 0) return;
        string text = CurrentContext.Document.GetText(line.Offset, Math.Min(line.Length, MaxColoredCharactersPerLine));
        var plain = Palette.ForGroup("Text");
        if (Palette.ForLine(text) is { } specialLine)
        {
            Paint(line.Offset, line.Offset + text.Length, specialLine);
            return;
        }
        if (plain.Background != null || plain.Bold || plain.Italic) Paint(line.Offset, line.Offset + text.Length, plain);
        foreach (var match in Tokens().EnumerateMatches(text))
        {
            string token = text.Substring(match.Index, match.Length);
            int start = line.Offset + match.Index;
            int end = start + match.Length;
            string group;
            if (token[0] is '(' or ';' || token.StartsWith("//")) group = "Comment";
            else if (token[0] == '%') group = "Delimiter";
            else if (token[0] == '/') group = "Skip";
            else
            {
                bool hasNumber = EditorColorSettings.TryAddressNumber(token, out char address, out decimal value);
                string? word = EditorColorSettings.NormalizeWord(token);
                group = hasNumber ? GroupFor(address, word) : word != null && HeidenhainWords.Contains(word) ? "Heidenhain" : "Text";
                var styles = Palette.ForWord(group, word, address, hasNumber, value);
                if (!hasNumber || styles.Letter == styles.Value)
                {
                    if (styles.Letter != plain) Paint(start, end, styles.Letter);
                }
                else
                {
                    if (styles.Letter != plain) Paint(start, start + 1, styles.Letter);
                    if (styles.Value != plain) Paint(start + 1, end, styles.Value);
                }
                continue;
            }
            Paint(start, end, Palette.ForGroup(group));
        }
    }

    private void Paint(int start, int end, EditorPalette.Ink style) => ChangeLinePart(start, end, element =>
    {
        var properties = element.TextRunProperties;
        properties.SetForegroundBrush(style.Foreground);
        properties.SetBackgroundBrush(style.Background);
        var type = properties.Typeface;
        var posture = style.Italic ? FontStyles.Italic : FontStyles.Normal;
        var weight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
        if (type.Style != posture || type.Weight != weight)
            properties.SetTypeface(new Typeface(type.FontFamily, posture, weight, type.Stretch));
    });

    private static string GroupFor(char address, string? code) => address switch
    {
        'G' => "G",
        'M' when code is "M0" or "M1" or "M2" => "Stop",
        'M' => "M",
        'O' or 'L' => "Program",
        'F' or 'S' => "Feed",
        'A' or 'B' or 'C' or 'X' or 'Y' or 'Z' or 'I' or 'J' or 'K' or 'U' or 'V' or 'W' => "Axis",
        'D' or 'E' or 'H' or 'P' or 'Q' or 'R' or '#' => "Parameter",
        'T' => "Tool",
        'N' => "Sequence",
        _ => "Text"
    };

    [GeneratedRegex(@"\([^)]*(?:\)|$)|(?:;|//).*|(?<![A-Za-z_])(?:[A-Za-z#][ \t]*[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)|[A-Za-z][A-Za-z_]*)|[%/]", RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();
}
