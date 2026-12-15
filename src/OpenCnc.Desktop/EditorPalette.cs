using System.Globalization;
using System.Windows;
using System.Windows.Media;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

public sealed class EditorPalette
{
    internal const int FirstRuleStyle = 64;
    internal sealed record Ink(SolidColorBrush Foreground, SolidColorBrush? Background, bool Bold, bool Italic);

    private readonly Dictionary<string, Ink> groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SolidColorBrush> legacy;
    private readonly CompiledRule[] rules;
    internal SolidColorBrush NotepadBackground { get; }
    internal SolidColorBrush? ActiveLine { get; }
    internal SolidColorBrush? PreviewBackground { get; }
    internal SolidColorBrush? GutterBackground { get; }
    internal SolidColorBrush? GutterText { get; }

    internal EditorPalette(bool dark, EditorColorSettings? settings = null, EditorTextStyle? alternateGutter = null)
    {
        settings ??= new();
        SolidColorBrush? Surface(string key) => BrushFromHex(settings.Styles.GetValueOrDefault(key)?.Background);
        NotepadBackground = Surface("NotepadBackground") ?? BrushFromHex(dark ? "#10151D" : "#FFFFFF")!;
        ActiveLine = Surface("ActiveLine");
        PreviewBackground = Surface("PreviewBackground");
        var gutter = settings.Styles.GetValueOrDefault("Gutter");
        GutterBackground = BrushFromHex(gutter?.Background ?? alternateGutter?.Background);
        GutterText = BrushFromHex(gutter?.Foreground ?? alternateGutter?.Foreground);
        if (GutterText == null && GutterBackground is { Color: var fill })
            GutterText = BrushFromHex(fill.R * 299 + fill.G * 587 + fill.B * 114 < 135000 ? "#ACB9C6" : "#526477");

        Ink Resolve(EditorTextStyle? style, Ink fallback) => new(BrushFromHex(style?.Foreground) ?? fallback.Foreground,
            BrushFromHex(style?.Background) ?? fallback.Background, style?.Bold ?? fallback.Bold, style?.Italic ?? fallback.Italic);
        var textDefaults = EditorColorSettings.Groups[0];
        var plain = Resolve(settings.Styles.GetValueOrDefault("Text"), new(BrushFromHex(dark ? textDefaults.Dark : textDefaults.Light)!, null, false, false));
        groups.Add("Text", plain);
        foreach (var (key, _, light, darkColor) in EditorColorSettings.Groups.Skip(1))
            groups.Add(key, Resolve(settings.Styles.GetValueOrDefault(key), plain with
            {
                Foreground = BrushFromHex(dark ? darkColor : light)!, Italic = key == "Comment" || plain.Italic
            }));
        legacy = settings.LegacyWordColors.Where(entry => EditorColorSettings.IsHexColor(entry.Value))
            .ToDictionary(entry => entry.Key, entry => BrushFromHex(entry.Value)!, StringComparer.Ordinal);
        rules = settings.Rules.Where(rule => rule.Style != new EditorTextStyle())
            .Select(rule => new CompiledRule(rule, Resolve(rule.Style, plain))).ToArray();
    }

    internal Ink ForGroup(string group) => groups[group];
    internal Ink? ForLine(string text) => rules.FirstOrDefault(rule => rule.Spec.Kind == EditorColorMatch.LinePrefix
        && text.AsSpan().TrimStart().StartsWith(rule.Spec.Match, StringComparison.OrdinalIgnoreCase))?.Style;

    internal (Ink Letter, Ink Value) ForWord(string group, string? word, char address, bool hasNumber, decimal value)
    {
        var fallback = groups[group];
        if (word != null && legacy.TryGetValue(word, out var color)) fallback = fallback with { Foreground = color };
        Ink? letterStyle = null;
        Ink? valueStyle = null;
        foreach (var rule in rules)
        {
            if (!rule.Matches(word, address, hasNumber, value)) continue;
            if (rule.Spec.Part != EditorColorPart.Value) letterStyle ??= rule.Style;
            if (rule.Spec.Part != EditorColorPart.Letter) valueStyle ??= rule.Style;
            if (letterStyle != null && valueStyle != null) break;
        }
        return (letterStyle ?? fallback, valueStyle ?? fallback);
    }

    internal IEnumerable<string> NativeColorEntries()
    {
        string Hex(Brush? brush) => brush is SolidColorBrush solid ? ToHex(solid.Color)[1..] : "-";
        string Style(int index, Ink ink) => FormattableString.Invariant($"style\t{index}\t{Hex(ink.Foreground)}\t{Hex(ink.Background)}\t{(ink.Bold ? 1 : 0) + (ink.Italic ? 2 : 0)}");
        yield return $"canvas\t{Hex(NotepadBackground)}\t{Hex(GutterText)}\t{Hex(GutterBackground)}\t{Hex(ActiveLine)}";
        for (int i = 0; i < EditorColorSettings.Groups.Count; i++) yield return Style(i, groups[EditorColorSettings.Groups[i].Key]);
        for (int i = 0; i < rules.Length; i++)
        {
            var rule = rules[i];
            int index = FirstRuleStyle + i;
            yield return Style(index, rule.Style);
            yield return FormattableString.Invariant($"rule\t{index}\t{(int)rule.Spec.Kind}\t{(int)rule.Spec.Part}\t{rule.Spec.Match}");
        }
        foreach (var (word, color) in legacy) yield return $"legacy\t{word}\t{Hex(color)}";
    }

    internal static bool TryColor(string? value, out Color color)
    {
        color = default;
        if (!EditorColorSettings.IsHexColor(value)) return false;
        uint rgb = uint.Parse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    internal static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    internal Brush ActiveLineBrush(Brush? canvas)
    {
        Color fill = (canvas as SolidColorBrush ?? NotepadBackground).Color;
        int target = fill.R * 299 + fill.G * 587 + fill.B * 114 < 135000 ? 255 : 0;
        byte Tint(byte channel) => (byte)((channel * 91 + target * 9) / 100);
        return ActiveLine ?? new SolidColorBrush(Color.FromRgb(Tint(fill.R), Tint(fill.G), Tint(fill.B)));
    }

    private static SolidColorBrush? BrushFromHex(string? value)
    {
        if (!TryColor(value, out var color)) return null;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed class CompiledRule
    {
        internal EditorColorRule Spec { get; }
        internal Ink Style { get; }
        private readonly HashSet<string> keys;
        private readonly char address;
        private readonly decimal lower, upper;

        internal CompiledRule(EditorColorRule spec, Ink style)
        {
            Spec = spec;
            Style = style;
            keys = spec.Match.Split(',').ToHashSet(StringComparer.Ordinal);
            if (spec.Kind != EditorColorMatch.Range) return;
            var ends = spec.Match.Split("..");
            EditorColorSettings.TryAddressNumber(ends[0], out address, out lower);
            EditorColorSettings.TryAddressNumber(ends[1], out _, out upper);
        }

        internal bool Matches(string? word, char letter, bool hasNumber, decimal value) => Spec.Kind switch
        {
            EditorColorMatch.Address => hasNumber && keys.Contains(letter.ToString()),
            EditorColorMatch.Word => word != null && (hasNumber || Spec.Part == EditorColorPart.Whole) && keys.Contains(word),
            EditorColorMatch.Range => hasNumber && letter == address && value >= lower && value <= upper,
            _ => false
        };
    }
}
