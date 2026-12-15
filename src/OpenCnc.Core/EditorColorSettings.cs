using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenCnc.Core;

public sealed record EditorTextStyle(string? Foreground = null, string? Background = null, bool? Bold = null, bool? Italic = null);

public enum EditorColorMatch { Address, Word, Range, LinePrefix }
public enum EditorColorPart { Whole, Letter, Value }

public sealed record EditorColorRule(EditorColorMatch Kind, string Match, EditorColorPart Part, EditorTextStyle Style);

public sealed class EditorColorSettings
{
    public const string FormatName = "OpenCNCLink.EditorColors";
    public const int MaxRules = 128;
    public const int MaxFileBytes = 256 * 1024;

    public static IReadOnlyList<(string Key, string Label, string Light, string Dark)> Groups { get; } = Array.AsReadOnly(new[]
    {
        ("Text", "Plain text", "#000000", "#EDF3F8"),
        ("G", "G commands", "#0000FF", "#86A8FF"),
        ("M", "M functions", "#0080FF", "#64C5FF"),
        ("Stop", "Program stops (M0–M2)", "#D74100", "#FFAD77"),
        ("Program", "Program IDs and calls (O, L)", "#0080FF", "#64C5FF"),
        ("Feed", "Feed and spindle (F, S)", "#800000", "#FF999F"),
        ("Axis", "Axes and arc centers", "#000000", "#EDF3F8"),
        ("Parameter", "Offsets and parameters", "#000000", "#EDF3F8"),
        ("Tool", "Tool numbers (T)", "#D74100", "#FFAD77"),
        ("Comment", "Comments", "#8080C0", "#B6ACED"),
        ("Delimiter", "Program delimiter (%)", "#FF0000", "#FF8282"),
        ("Skip", "Block skip (/)", "#D74100", "#FFAD77"),
        ("Sequence", "Block numbers (N)", "#000000", "#EDF3F8"),
        ("Heidenhain", "HEIDENHAIN commands", "#0080FF", "#64C5FF")
    });

    public static IReadOnlyList<(string Key, string Label)> Surfaces { get; } = Array.AsReadOnly(new[]
    {
        ("NotepadBackground", "Notepad++ background"),
        ("ActiveLine", "Active line highlight"),
        ("PreviewBackground", "Preview background"),
        ("Gutter", "Line numbers and gutter")
    });

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public string Format { get; init; } = FormatName;
    public int Version { get; init; } = 1;
    public string? Name { get; set; }
    public Dictionary<string, EditorTextStyle> Styles { get; init; } = new(StringComparer.Ordinal);
    public List<EditorColorRule> Rules { get; init; } = [];
    public Dictionary<string, string> LegacyWordColors { get; init; } = new(StringComparer.Ordinal);

    public EditorColorSettings Copy() => new()
    {
        Name = Name,
        Styles = new(Styles, StringComparer.Ordinal),
        Rules = [.. Rules],
        LegacyWordColors = new(LegacyWordColors, StringComparer.Ordinal)
    };

    public static EditorColorSettings Parse(string text)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(text) > MaxFileBytes) throw new InvalidDataException("The color preset is too large.");
        using var document = JsonDocument.Parse(text);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String
            || format.GetString() != FormatName || !document.RootElement.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1)
            throw new InvalidDataException("Choose a version 1 OpenCNC Link color preset.");
        var settings = JsonSerializer.Deserialize<EditorColorSettings>(text, Json) ?? throw new InvalidDataException("The color preset is empty.");
        settings.Validate();
        return settings;
    }

    public static EditorColorSettings ReadStored(string text)
    {
        using var document = JsonDocument.Parse(text);
        if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("format", out _)) return Parse(text);
        var previous = JsonSerializer.Deserialize<Dictionary<string, string>>(text) ?? [];
        var settings = new EditorColorSettings();
        foreach (var (key, color) in previous)
        {
            if (!IsHexColor(color)) continue;
            if (key == "NotepadBackground") settings.Styles[key] = new(Background: color.ToUpperInvariant());
            else if (Groups.Any(group => group.Key == key)) settings.Styles[key] = new(Foreground: color.ToUpperInvariant());
            else if (NormalizeWord(key) == key && key.Length > 1 && key[0] is 'G' or 'M') settings.LegacyWordColors[key] = color.ToUpperInvariant();
        }
        return settings;
    }

    public string Serialize()
    {
        Validate();
        return JsonSerializer.Serialize(this, Json) + Environment.NewLine;
    }

    private void Validate()
    {
        if (Format != FormatName || Version != 1 || Name?.Length > 80 || Styles == null || Rules == null || LegacyWordColors == null)
            throw new InvalidDataException("The color preset is incomplete or has an unsupported version.");
        foreach (var (key, style) in Styles)
        {
            if (!Groups.Any(group => group.Key == key) && !Surfaces.Any(surface => surface.Key == key))
                throw new InvalidDataException($"Unknown color group '{key}'.");
            ValidateStyle(style);
        }
        if (Rules.Count > MaxRules) throw new InvalidDataException($"A color preset can contain up to {MaxRules} rules.");
        for (int i = 0; i < Rules.Count; i++)
        {
            var rule = Rules[i];
            if (rule == null) throw new InvalidDataException($"Rule {i + 1} is empty.");
            if (!TryNormalizeRule(rule.Kind, rule.Match, rule.Part, out var match, out var explanation))
                throw new InvalidDataException($"Rule {i + 1} is invalid. {explanation}");
            ValidateStyle(rule.Style);
            Rules[i] = rule with { Match = match };
        }
        foreach (var (word, color) in LegacyWordColors)
            if (NormalizeWord(word) != word || !IsHexColor(color)) throw new InvalidDataException("An existing word color is invalid.");
    }

    private static void ValidateStyle(EditorTextStyle? style)
    {
        if (style == null || (style.Foreground != null && !IsHexColor(style.Foreground)) || (style.Background != null && !IsHexColor(style.Background)))
            throw new InvalidDataException("Use #RRGGBB for text and background colors.");
    }

    public static bool IsHexColor(string? value) => value is { Length: 7 } && value[0] == '#'
        && uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);

    public static bool TryNormalizeRule(EditorColorMatch kind, string? pattern, EditorColorPart part, out string match, out string error)
    {
        match = "";
        error = "Enter a match for this rule.";
        string value = pattern?.Trim() ?? "";
        if (!Enum.IsDefined(part) || value.Length is 0 or > 160 || value.Any(ch => ch is < ' ' or > '~')) return false;
        switch (kind)
        {
            case EditorColorMatch.LinePrefix:
                if (part != EditorColorPart.Whole || value.Length > 64)
                {
                    error = "Use a line prefix of up to 64 characters.";
                    return false;
                }
                match = value.ToUpperInvariant();
                return true;
            case EditorColorMatch.Range:
                var ends = value.Split("..", StringSplitOptions.TrimEntries);
                if (ends.Length == 2 && TryAddressNumber(ends[0], out char first, out decimal lower)
                    && TryAddressNumber(ends[1], out char last, out decimal upper) && first == last && lower <= upper)
                {
                    match = NumberWord(first, lower) + ".." + NumberWord(last, upper);
                    return true;
                }
                error = "Enter an ascending range for one address, such as G54..G59 or X-5..X0.";
                return false;
            case EditorColorMatch.Address:
            case EditorColorMatch.Word:
                var items = value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
                var normalized = items.Select(item => kind == EditorColorMatch.Address
                    ? item.Length == 1 && IsAddress(item[0]) ? item.ToUpperInvariant() : null
                    : NormalizeWord(item)).ToArray();
                if (normalized.Length != 0 && normalized.All(item => item != null))
                {
                    match = string.Join(',', normalized.Distinct(StringComparer.Ordinal));
                    return true;
                }
                error = kind == EditorColorMatch.Address ? "Enter address letters such as F, S or X." : "Enter words such as G0, M8, X-2 or BEGIN.";
                return false;
            default:
                return false;
        }
    }

    public static string? NormalizeWord(string word)
    {
        if (TryAddressNumber(word, out char address, out decimal value)) return NumberWord(address, value);
        return word.Length is > 0 and <= 24 && char.IsAsciiLetter(word[0]) && word.All(ch => char.IsAsciiLetter(ch) || ch == '_')
            ? word.ToUpperInvariant() : null;
    }

    public static bool TryAddressNumber(string word, out char address, out decimal value)
    {
        address = word.Length > 0 ? char.ToUpperInvariant(word[0]) : '\0';
        value = 0;
        return word.Length is > 1 and <= 26 && IsAddress(address)
            && decimal.TryParse(word.AsSpan(1).Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsAddress(char ch) => char.IsAsciiLetter(ch) || ch == '#';

    private static string NumberWord(char address, decimal number) => address + number.ToString("0.########################", CultureInfo.InvariantCulture);
}
