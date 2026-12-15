using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

public partial class EditorColorsDialog : Window
{
    private const string FileFilter = "OpenCNC Link color preferences (*.opencnc-colors.json)|*.opencnc-colors.json|JSON files (*.json)|*.json";
    private const string SampleProgram = """
        [   TOOL 11 | Setup report
        [   X min -1.8301
        O00001
        (FINISH THE FACE)
        N500 T0505 M8
        G50 S1500
        G40
        G97 S1500 M3
        G54 G00 X.594 Z.1
        G01 X.598 F.002
        G02 X.608 R.0195
        G28 U0 W0
        M1
        %
        """;
    private readonly bool dark;
    private readonly EditorTextStyle? alternateGutter;
    private bool updating;

    internal EditorColorSettings Colors { get; private set; }

    internal EditorColorsDialog(Window owner, string theme, EditorColorSettings colors, EditorTextStyle? alternateGutter)
    {
        dark = theme == "dark";
        this.alternateGutter = alternateGutter;
        Colors = colors.Copy();
        InitializeComponent();
        Owner = owner;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
        MatchKind.ItemsSource = new Choice<EditorColorMatch>[]
        {
            new(EditorColorMatch.Address, "Address letters"), new(EditorColorMatch.Word, "Exact words"),
            new(EditorColorMatch.Range, "Address range"), new(EditorColorMatch.LinePrefix, "Line starts with")
        };
        MatchPart.ItemsSource = new Choice<EditorColorPart>[]
        {
            new(EditorColorPart.Whole, "Whole match"), new(EditorColorPart.Letter, "Address letter"), new(EditorColorPart.Value, "Numeric value")
        };
        MatchKind.SelectedValuePath = MatchPart.SelectedValuePath = "Value";
        RefreshRows(key: "NotepadBackground");
        NativeWindowFrame.ConfigureDialog(this);
    }

    private sealed record Choice<T>(T Value, string Label);

    private sealed class Row(string label, string? key = null, int index = -1, bool legacy = false) : INotifyPropertyChanged
    {
        public string Label { get; private set; } = label;
        internal string? Key { get; } = key;
        internal int Index { get; } = index;
        internal bool Legacy { get; } = legacy;
        public event PropertyChangedEventHandler? PropertyChanged;
        internal void Rename(string text)
        {
            if (text == Label) return;
            Label = text;
            PropertyChanged?.Invoke(this, new(nameof(Label)));
        }
    }

    private static string RuleLabelFor(EditorColorRule rule) => rule.Kind switch
    {
        EditorColorMatch.Address => $"Address · {rule.Match}",
        EditorColorMatch.Range => $"Range · {rule.Match}",
        EditorColorMatch.LinePrefix => $"Line prefix · {rule.Match}",
        _ => $"Word · {rule.Match}"
    };

    private void RefreshRows(string? key = null, int index = -1)
    {
        ThemeLabel.Text = $"{(dark ? "Dark" : "Light")} theme" + (string.IsNullOrEmpty(Colors.Name) ? "" : $" · {Colors.Name}");
        var rows = Colors.Rules.Select((rule, i) => new Row(RuleLabelFor(rule), index: i))
            .Concat(EditorColorSettings.Surfaces.Select(surface => new Row(surface.Label, surface.Key)))
            .Concat(EditorColorSettings.Groups.Select(group => new Row(group.Label, group.Key)))
            .Concat(Colors.LegacyWordColors.Keys.Order(StringComparer.Ordinal).Select(word => new Row($"Word · {word}", word, legacy: true))).ToArray();
        RulesList.ItemsSource = rows;
        var selected = rows.FirstOrDefault(row => index >= 0 ? row.Index == index : key != null && row.Key == key) ?? rows[0];
        RulesList.SelectedItem = selected;
        RulesList.ScrollIntoView(selected);
    }

    private void SelectRule(object sender, SelectionChangedEventArgs e)
    {
        if (RulesList.SelectedItem is not Row row) return;
        updating = true;
        bool isRule = row.Index >= 0;
        bool canvas = row.Key is "NotepadBackground" or "PreviewBackground" or "ActiveLine";
        Matcher.Visibility = isRule ? Visibility.Visible : Visibility.Collapsed;
        ForegroundFields.Visibility = canvas ? Visibility.Collapsed : Visibility.Visible;
        BackgroundFields.Visibility = row.Legacy ? Visibility.Collapsed : Visibility.Visible;
        FontFields.Visibility = canvas || row.Legacy || row.Key == "Gutter" ? Visibility.Collapsed : Visibility.Visible;
        MoveUpButton.IsEnabled = row.Index > 0;
        MoveDownButton.IsEnabled = isRule && row.Index < Colors.Rules.Count - 1;
        RemoveButton.IsEnabled = isRule || row.Legacy;
        var style = isRule ? Colors.Rules[row.Index].Style : row.Legacy
            ? new EditorTextStyle(Foreground: Colors.LegacyWordColors.GetValueOrDefault(row.Key!)) : Colors.Styles.GetValueOrDefault(row.Key!) ?? new();
        if (isRule)
        {
            var rule = Colors.Rules[row.Index];
            MatchKind.SelectedValue = rule.Kind;
            MatchPart.SelectedValue = rule.Part;
            MatchText.Text = rule.Match;
            UpdateMatchHint(rule.Kind);
        }
        HexColor.Text = style.Foreground ?? "";
        BackgroundHex.Text = style.Background ?? "";
        BoldStyle.IsChecked = style.Bold;
        ItalicStyle.IsChecked = style.Italic;
        RuleLabel.Text = row.Label;
        updating = false;
        ShowError("");
        RefreshSample(row);
    }

    private void UpdateMatchHint(EditorColorMatch kind)
    {
        MatchPart.IsEnabled = kind != EditorColorMatch.LinePrefix;
        MatchHint.Text = kind switch
        {
            EditorColorMatch.Address => "Example: F, S to match feed and spindle values.",
            EditorColorMatch.Word => "Example: G0, G28, M8, or BEGIN. Leading zeros match the same address value.",
            EditorColorMatch.Range => "Example: G54..G59 or X-5..X0. Both endpoints are included.",
            _ => "Example: [ to highlight setup-report lines, including indented lines."
        };
    }

    private void ChangeMatch(object sender, RoutedEventArgs e) => ApplyFields();
    private void ChangeStyle(object sender, RoutedEventArgs e) => ApplyFields();

    private void ApplyFields()
    {
        if (updating || RulesList?.SelectedItem is not Row row) return;
        string? foreground = HexColor.Text.Length == 0 ? null : HexColor.Text.ToUpperInvariant();
        string? background = BackgroundHex.Text.Length == 0 ? null : BackgroundHex.Text.ToUpperInvariant();
        if ((foreground != null && !EditorColorSettings.IsHexColor(foreground)) || (background != null && !EditorColorSettings.IsHexColor(background)))
        {
            ShowError("Enter #RRGGBB or leave the field blank to inherit.");
            return;
        }
        var style = new EditorTextStyle(foreground, background, BoldStyle.IsChecked, ItalicStyle.IsChecked);
        if (row.Index >= 0 && MatchKind.SelectedValue is EditorColorMatch kind)
        {
            UpdateMatchHint(kind);
            var part = kind == EditorColorMatch.LinePrefix ? EditorColorPart.Whole : (EditorColorPart?)MatchPart.SelectedValue ?? EditorColorPart.Whole;
            if (!EditorColorSettings.TryNormalizeRule(kind, MatchText.Text, part, out var match, out var message))
            {
                ShowError(message);
                return;
            }
            var rule = new EditorColorRule(kind, match, part, style);
            Colors.Rules[row.Index] = rule;
            row.Rename(RuleLabelFor(rule));
            RuleLabel.Text = row.Label;
        }
        else if (row.Legacy)
        {
            if (foreground == null) Colors.LegacyWordColors.Remove(row.Key!);
            else Colors.LegacyWordColors[row.Key!] = foreground;
        }
        else if (row.Key != null)
        {
            if (style == new EditorTextStyle()) Colors.Styles.Remove(row.Key);
            else Colors.Styles[row.Key] = style;
        }
        ShowError("");
        RefreshSample(row);
    }

    private void ShowError(string message)
    {
        ColorError.Text = message;
        SaveButton.IsEnabled = ExportButton.IsEnabled = message.Length == 0;
    }

    private void RefreshSample(Row row)
    {
        var palette = new EditorPalette(dark, Colors, alternateGutter);
        Sample.Palette = palette;
        Sample.Background = row.Key == "PreviewBackground" ? palette.PreviewBackground ?? (Brush)FindResource("Background") : palette.NotepadBackground;
        string? example = null;
        if (row.Index >= 0)
        {
            var rule = Colors.Rules[row.Index];
            example = rule.Kind switch
            {
                EditorColorMatch.LinePrefix => rule.Match + "  Example line",
                EditorColorMatch.Address => string.Join(' ', rule.Match.Split(',').Select(letter => letter + "12")),
                EditorColorMatch.Range => rule.Match.Replace("..", " "),
                _ => rule.Match.Replace(',', ' ')
            };
        }
        else if (row.Legacy) example = row.Key;
        Sample.ProgramText = example == null ? SampleProgram : example + "\n" + SampleProgram;
        Sample.Options.HighlightCurrentLine = row.Key == "ActiveLine";
        Sample.TextArea.TextView.CurrentLineBackground = palette.ActiveLineBrush(Sample.Background);
        ForegroundSwatch.Background = Swatch(HexColor.Text, row, foreground: true, palette);
        BackgroundSwatch.Background = Swatch(BackgroundHex.Text, row, foreground: false, palette);
    }

    private Brush Swatch(string hex, Row row, bool foreground, EditorPalette palette)
    {
        if (EditorPalette.TryColor(hex, out var value)) return new SolidColorBrush(value);
        if (row.Key == "Gutter") return (foreground ? palette.GutterText : palette.GutterBackground)
            ?? (Brush)FindResource(foreground ? "Muted" : "Background");
        if (row.Key == "PreviewBackground") return palette.PreviewBackground ?? (Brush)FindResource("Background");
        if (row.Key == "NotepadBackground") return palette.NotepadBackground;
        if (row.Key == "ActiveLine") return palette.ActiveLineBrush(palette.NotepadBackground);
        var fallback = palette.ForGroup(row.Key != null && !row.Legacy ? row.Key : "Text");
        return foreground ? fallback.Foreground : fallback.Background ?? palette.NotepadBackground;
    }

    private void ChooseForeground(object sender, RoutedEventArgs e) => PickColor(HexColor, ForegroundSwatch);
    private void ChooseBackground(object sender, RoutedEventArgs e) => PickColor(BackgroundHex, BackgroundSwatch);

    private void PickColor(TextBox field, Border swatch)
    {
        var picker = new EditorColorPicker(this, ((SolidColorBrush)swatch.Background).Color);
        if (picker.ShowDialog() == true) field.Text = EditorPalette.ToHex(picker.SelectedColor);
    }

    private void AddRule(object sender, RoutedEventArgs e)
    {
        if (Colors.Rules.Count == EditorColorSettings.MaxRules) { FileStatus.Text = $"The preset has {Colors.Rules.Count} rules."; return; }
        Colors.Rules.Add(new(EditorColorMatch.Word, "G54", EditorColorPart.Whole, new()));
        RefreshRows(index: Colors.Rules.Count - 1);
        MatchText.Focus();
        MatchText.SelectAll();
    }

    private void MoveUp(object sender, RoutedEventArgs e) => MoveRule(-1);
    private void MoveDown(object sender, RoutedEventArgs e) => MoveRule(1);

    private void MoveRule(int direction)
    {
        if (RulesList.SelectedItem is not Row { Index: >= 0 } row) return;
        int position = row.Index + direction;
        if (position < 0 || position >= Colors.Rules.Count) return;
        (Colors.Rules[position], Colors.Rules[row.Index]) = (Colors.Rules[row.Index], Colors.Rules[position]);
        RefreshRows(index: position);
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (RulesList.SelectedItem is not Row row) return;
        if (row.Index >= 0) Colors.Rules.RemoveAt(row.Index);
        else if (row.Legacy) Colors.LegacyWordColors.Remove(row.Key!);
        RefreshRows(index: Math.Min(row.Index, Colors.Rules.Count - 1));
    }

    private void UndoRule(object sender, RoutedEventArgs e)
    {
        if (RulesList.SelectedItem is not Row row) return;
        if (row.Index >= 0) Colors.Rules[row.Index] = Colors.Rules[row.Index] with { Style = new() };
        else if (row.Legacy) Colors.LegacyWordColors.Remove(row.Key!);
        else Colors.Styles.Remove(row.Key!);
        RefreshRows(row.Key, row.Index);
    }

    private void ResetDefaults(object sender, RoutedEventArgs e)
    {
        Colors = new();
        RefreshRows(key: "NotepadBackground");
        FileStatus.Text = "Defaults loaded into this draft.";
    }

    private void ImportColors(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import editor colors", Filter = FileFilter };
        if (dialog.ShowDialog(this) != true) return;
        ImportFile(dialog.FileName);
    }

    internal void ImportFile(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > EditorColorSettings.MaxFileBytes) throw new InvalidDataException("The color preset is too large.");
            using var reader = new StreamReader(file);
            Colors = EditorColorSettings.Parse(reader.ReadToEnd());
            RefreshRows();
            FileStatus.Text = "Preset loaded. Save colors to apply it.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            FileStatus.Text = "Import failed. " + ex.Message;
        }
    }

    private void ExportColors(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export editor colors", Filter = FileFilter, FileName = "OpenCNC.opencnc-colors.json", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true) return;
        ExportFile(dialog.FileName);
    }

    internal void ExportFile(string path)
    {
        var temporary = path + ".new-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, Colors.Serialize());
            File.Move(temporary, path, overwrite: true);
            FileStatus.Text = "Color preset exported.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            FileStatus.Text = "Export failed. " + ex.Message;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private void Save(object sender, RoutedEventArgs e) => DialogResult = true;
}
