using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit.Document;
using OpenCnc.Core;

namespace OpenCnc.Desktop;

public partial class ProgramEditorWindow
{
    private void EditCommand(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string command }) RunEditCommand(command);
    }

    private void RunEditCommand(string command)
    {
        if (active == null) return;
        Editor.Focus();
        if (Editor.IsReadOnly && command is not ("Copy" or "Select all")) return;
        switch (command)
        {
            case "Undo": Editor.Undo(); break;
            case "Redo": Editor.Redo(); break;
            case "Cut": Editor.Cut(); break;
            case "Copy": Editor.Copy(); break;
            case "Paste": Editor.Paste(); break;
            case "Select all": Editor.SelectAll(); break;
            case "Duplicate": DuplicateSelection(); break;
            case "Delete lines": DeleteSelectedLines(); break;
            case "Move up": MoveLines(up: true); break;
            case "Move down": MoveLines(up: false); break;
            case "Indent": TransformLines(line => "    " + line); break;
            case "Outdent": TransformLines(Outdent); break;
            case "Trim": TransformLines(line => line.TrimEnd(' ', '\t'), all: true); break;
            case "Uppercase": ChangeCase(uppercase: true); break;
            case "Lowercase": ChangeCase(uppercase: false); break;
        }
    }

    private bool CheckLength(long length)
    {
        if (length <= ProgramDocument.MaxEditableBytes) return true;
        Status.Text = "The result exceeds the editor's 2 MiB limit.";
        return false;
    }

    private bool ReplaceTextRange(int offset, int length, string value)
    {
        if (!CheckLength((long)Editor.Document.TextLength - length + value.Length)) return false;
        Editor.Document.Replace(offset, length, value);
        return true;
    }

    private (DocumentLine First, DocumentLine Last) SelectedLines()
    {
        int first = Editor.SelectionLength == 0 ? Editor.CaretOffset : Editor.SelectionStart;
        int last = first + Math.Max(0, Editor.SelectionLength - 1);
        return (Editor.Document.GetLineByOffset(first), Editor.Document.GetLineByOffset(last));
    }

    private void DuplicateSelection()
    {
        if (Editor.SelectionLength > 0)
        {
            int end = Editor.SelectionStart + Editor.SelectionLength;
            string selected = Editor.SelectedText;
            if (ReplaceTextRange(end, 0, selected)) SelectText(end, selected.Length);
            return;
        }

        var (line, _) = SelectedLines();
        string text = Editor.Document.GetText(line.Offset, line.Length);
        int endOfLine = line.EndOffset;
        if (ReplaceTextRange(endOfLine, 0, Newline + text)) SelectText(endOfLine + Newline.Length, 0);
    }

    private void DeleteSelectedLines()
    {
        var (first, last) = SelectedLines();
        int start = first.Offset;
        int end = last.Offset + last.TotalLength;
        if (last.NextLine == null && first.PreviousLine is { } before) start = before.EndOffset;
        Editor.Document.Remove(start, end - start);
        SelectText(Math.Min(start, Editor.Document.TextLength), 0);
    }

    private void MoveLines(bool up)
    {
        var (first, last) = SelectedLines();
        var neighbor = up ? first.PreviousLine : last.NextLine;
        if (neighbor == null) return;
        int limit = last.EndOffset - first.Offset;
        string moved = Editor.Document.GetText(first.Offset, limit);
        string adjacent = Editor.Document.GetText(neighbor.Offset, neighbor.Length);
        int start = up ? neighbor.Offset : first.Offset;
        int end = up ? last.EndOffset : neighbor.EndOffset;
        string replacement = up ? moved + Newline + adjacent : adjacent + Newline + moved;
        if (ReplaceTextRange(start, end - start, replacement))
            SelectText(up ? start : start + adjacent.Length + Newline.Length, limit);
    }

    private void TransformLines(Func<string, string> transform, bool all = false)
    {
        var (first, last) = all ? (Editor.Document.GetLineByNumber(1), Editor.Document.GetLineByNumber(Editor.Document.LineCount)) : SelectedLines();
        int start = first.Offset;
        int length = last.EndOffset - start;
        int caret = Editor.CaretOffset;
        bool selected = Editor.SelectionLength != 0;
        string before = Editor.Document.GetText(start, length);
        long size = 0;
        var lines = before.Split(Newline);
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = transform(lines[i]);
            size += lines[i].Length + (i == 0 ? 0 : Newline.Length);
            if (!CheckLength((long)Editor.Document.TextLength - length + size)) return;
        }
        string after = string.Join(Newline, lines);
        if (before == after) return;
        if (ReplaceTextRange(start, length, after))
        {
            if (all) SelectText(Math.Min(caret, Editor.Document.TextLength), 0);
            else if (selected) SelectText(start, after.Length);
            else SelectText(start + Math.Clamp(caret - start + after.Length - length, 0, after.Length), 0);
        }
    }

    private static string Outdent(string line)
    {
        if (line.StartsWith('\t')) return line[1..];
        int count = Math.Min(4, line.Length - line.TrimStart(' ').Length);
        return line[count..];
    }

    private void ChangeCase(bool uppercase)
    {
        if (Editor.SelectionLength == 0) { Status.Text = "Select text to change its case."; return; }
        int start = Editor.SelectionStart;
        string text = uppercase ? Editor.SelectedText.ToUpperInvariant() : Editor.SelectedText.ToLowerInvariant();
        if (ReplaceTextRange(start, Editor.SelectionLength, text)) SelectText(start, text.Length);
    }

    private void ToggleWrap(object sender, RoutedEventArgs e) => Editor.WordWrap = ((MenuItem)sender).IsChecked;

    private void ToggleWhitespace(object sender, RoutedEventArgs e)
    {
        bool visible = ((MenuItem)sender).IsChecked;
        Editor.Options.ShowSpaces = Editor.Options.ShowTabs = Editor.Options.ShowEndOfLine = visible;
    }

    private void ToggleLineNumbers(object sender, RoutedEventArgs e) => Editor.ShowLineNumbers = ((MenuItem)sender).IsChecked;

    private void ChangeZoom(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !int.TryParse(tag, out int delta)) return;
        Editor.FontSize = delta == 0 ? baseFontSize : Math.Clamp(Editor.FontSize + delta, 8, 32);
    }
}
