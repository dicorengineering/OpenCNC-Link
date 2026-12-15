using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Document;

namespace OpenCnc.Desktop;

public partial class ProgramEditorWindow
{
    private const int ResultLimit = 500;
    private const int BookmarkLimit = 10_000;
    private int? emptyMatchOffset;

    private void OpenSearch(object sender, RoutedEventArgs e) => ShowSearch();

    private void ShowSearch()
    {
        if (active == null) return;
        SearchTools.Visibility = Visibility.Visible;
        if (Editor.SelectedText is { Length: > 0 and <= 512 } selected && selected.AsSpan().IndexOfAny('\r', '\n') < 0)
            FindText.Text = selected;
        FindText.Focus();
        FindText.SelectAll();
    }

    private void CloseSearch(object sender, RoutedEventArgs e)
    {
        SearchTools.Visibility = Visibility.Collapsed;
        Editor.Focus();
    }

    private void HandleFindKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        FindMatch(Keyboard.Modifiers == ModifierKeys.Shift);
    }

    private void FindNext(object sender, RoutedEventArgs e) => FindMatch(false);
    private void FindPrevious(object sender, RoutedEventArgs e) => FindMatch(true);

    private Regex? SearchPattern(bool backwards = false)
    {
        if (active == null || FindText.Text.Length == 0)
        {
            Status.Text = "Enter text to find.";
            return null;
        }
        string pattern = UseRegex.IsChecked == true ? FindText.Text : Regex.Escape(FindText.Text);
        if (WholeWord.IsChecked == true) pattern = $@"(?<!\w)(?:{pattern})(?!\w)";
        var options = RegexOptions.CultureInvariant | RegexOptions.Multiline;
        if (MatchCase.IsChecked != true) options |= RegexOptions.IgnoreCase;
        if (backwards) options |= RegexOptions.RightToLeft;
        return new Regex(pattern, options, TimeSpan.FromMilliseconds(350));
    }

    private void RunSearch(Action<Regex, string> action, bool backwards = false)
    {
        try { if (SearchPattern(backwards) is { } pattern) action(pattern, Editor.Text); }
        catch (ArgumentException ex) { Status.Text = ex.Message; }
        catch (RegexMatchTimeoutException) { Status.Text = "The search timed out. Try a more specific pattern."; }
    }

    private void FindMatch(bool backwards)
    {
        if (FindText.Text.Length == 0) { ShowSearch(); return; }
        RunSearch((pattern, text) => SelectNext(pattern, text, backwards), backwards);
    }

    private Match SelectNext(Regex pattern, string text, bool backwards)
    {
        int start = Editor.SelectionLength == 0 ? Editor.CaretOffset : Editor.SelectionStart;
        if (!backwards) start += Editor.SelectionLength;
        if (Editor.SelectionLength == 0 && emptyMatchOffset == start) start += backwards ? -1 : 1;
        Match match = start >= 0 && start <= text.Length ? pattern.Match(text, start) : Match.Empty;
        bool wrapped = !match.Success;
        if (wrapped) match = pattern.Match(text);
        if (!match.Success) { Status.Text = "No match found."; return match; }

        SelectText(match.Index, match.Length);
        emptyMatchOffset = match.Length == 0 ? match.Index : null;
        Status.Text = wrapped ? "Search wrapped." : "Match selected.";
        return match;
    }

    private void SelectText(int index, int length)
    {
        Editor.Select(index, length);
        Editor.CaretOffset = index + length;
        var location = Editor.Document.GetLocation(index);
        Editor.ScrollTo(location.Line, location.Column);
    }

    private void ReplaceNext(object sender, RoutedEventArgs e)
    {
        if (Editor.IsReadOnly) return;
        RunSearch((pattern, text) =>
        {
            var match = Editor.SelectionLength > 0 ? pattern.Match(text, Editor.SelectionStart) : Match.Empty;
            if (!match.Success || match.Index != Editor.SelectionStart || match.Length != Editor.SelectionLength)
                match = SelectNext(pattern, text, false);
            if (!match.Success) return;
            string replacement = ReplacementFor(match);
            if (!ReplaceTextRange(match.Index, match.Length, replacement)) return;
            SelectText(match.Index + replacement.Length, 0);
            Status.Text = "Replaced one match.";
        });
    }

    private void ReplaceAll(object sender, RoutedEventArgs e)
    {
        if (Editor.IsReadOnly) return;
        RunSearch((pattern, text) =>
        {
            var result = new StringBuilder(text.Length);
            var offsets = new OffsetChangeMap();
            int from = 0;
            int count = 0;
            for (Match match = pattern.Match(text); match.Success; match = match.NextMatch())
            {
                string replacement = ReplacementFor(match);
                if (!CheckLength((long)result.Length + match.Index - from + replacement.Length)) return;
                result.Append(text.AsSpan(from, match.Index - from));
                if (match.Length != replacement.Length) offsets.Add(new(result.Length, match.Length, replacement.Length, true, true));
                result.Append(replacement);
                from = match.Index + match.Length;
                count++;
            }
            if (count == 0) { Status.Text = "No match found."; return; }
            if (!CheckLength((long)result.Length + text.Length - from)) return;
            result.Append(text.AsSpan(from));
            Editor.Document.Replace(0, text.Length, result.ToString(), offsets);
            Status.Text = $"Replaced {count:N0} matches.";
        });
    }

    private string ReplacementFor(Match match) => UseRegex.IsChecked == true ? match.Result(ReplaceText.Text) : ReplaceText.Text;

    private void FindAll(object sender, RoutedEventArgs e) => RunSearch((pattern, text) =>
    {
        var results = new List<EditorResult>();
        int count = 0;
        for (Match match = pattern.Match(text); match.Success; match = match.NextMatch())
        {
            if (results.Count < ResultLimit) results.Add(ResultAt(match.Index, match.Length));
            count++;
        }
        ShowResults(count > ResultLimit ? $"{count:N0} matches · showing first {ResultLimit:N0}" : $"{count:N0} matches", results);
    });

    private void BookmarkMatches(object sender, RoutedEventArgs e) => RunSearch((pattern, text) =>
    {
        if (active is not { } tab) return;
        var marked = BookmarkLines(tab).Select(line => line.LineNumber).ToHashSet();
        for (Match hit = pattern.Match(text); hit.Success && marked.Count < BookmarkLimit; hit = hit.NextMatch())
        {
            var line = tab.Document.GetLineByOffset(hit.Index);
            if (marked.Add(line.LineNumber)) AddBookmark(tab, line);
        }
        RefreshBookmarkMargin();
        ShowBookmarks(sender, e);
    });

    private void GoToLine(object sender, RoutedEventArgs e) => PromptForLine();

    private void PromptForLine()
    {
        if (active == null) return;
        int count = Editor.Document.LineCount;
        string? value = TextPrompt.Ask("Go to line", $"Enter a line from 1 to {count:N0}.", Editor.TextArea.Caret.Line.ToString(), "Go to line", owner: this);
        if (value == null) return;
        if (!int.TryParse(value, out int line) || line < 1 || line > count)
        {
            Status.Text = $"Enter a line from 1 to {count:N0}.";
            return;
        }
        SelectText(Editor.Document.GetLineByNumber(line).Offset, 0);
        Editor.Focus();
    }

    private static IEnumerable<DocumentLine> BookmarkLines(ProgramTab tab) => tab.Bookmarks.Where(anchor => !anchor.IsDeleted)
        .Select(anchor => tab.Document.GetLineByOffset(anchor.Offset)).DistinctBy(line => line.LineNumber).OrderBy(line => line.LineNumber);

    private void RefreshBookmarkMargin() => bookmarkMargin.ShowLines(active is { } tab
        ? BookmarkLines(tab).Select(line => line.LineNumber) : []);

    private static void AddBookmark(ProgramTab tab, DocumentLine line)
    {
        var anchor = tab.Document.CreateAnchor(line.Offset);
        anchor.MovementType = AnchorMovementType.AfterInsertion;
        tab.Bookmarks.Add(anchor);
    }

    private void ToggleBookmark(object sender, RoutedEventArgs e) => ToggleCurrentBookmark();

    private void ToggleCurrentBookmark()
    {
        if (active is not { } tab) return;
        var line = tab.Document.GetLineByNumber(Editor.TextArea.Caret.Line);
        tab.Bookmarks.RemoveAll(anchor => anchor.IsDeleted);
        if (tab.Bookmarks.RemoveAll(anchor => tab.Document.GetLineByOffset(anchor.Offset) == line) > 0)
        {
            RefreshBookmarkMargin();
            Status.Text = $"Cleared bookmark on line {line.LineNumber:N0}.";
            return;
        }
        if (tab.Bookmarks.Count >= BookmarkLimit) { Status.Text = $"Bookmark limit is {BookmarkLimit:N0}."; return; }
        AddBookmark(tab, line);
        RefreshBookmarkMargin();
        Status.Text = $"Bookmarked line {line.LineNumber:N0}.";
    }

    private void NextBookmark(object sender, RoutedEventArgs e) => JumpBookmark(false);
    private void PreviousBookmark(object sender, RoutedEventArgs e) => JumpBookmark(true);

    private void JumpBookmark(bool backwards)
    {
        if (active is not { } tab) return;
        var lines = BookmarkLines(tab).ToArray();
        if (lines.Length == 0) { Status.Text = "No bookmarks."; return; }
        int current = Editor.TextArea.Caret.Line;
        var line = backwards ? lines.LastOrDefault(line => line.LineNumber < current) ?? lines[^1]
            : lines.FirstOrDefault(line => line.LineNumber > current) ?? lines[0];
        SelectText(line.Offset, 0);
        Editor.Focus();
    }

    private void ShowBookmarks(object sender, RoutedEventArgs e)
    {
        if (active is not { } tab) return;
        var marked = BookmarkLines(tab).ToArray();
        string title = marked.Length > ResultLimit ? $"{marked.Length:N0} bookmarks · showing first {ResultLimit:N0}" : $"{marked.Length:N0} bookmarks";
        ShowResults(title, marked.Take(ResultLimit).Select(line => ResultAt(line.Offset, 0)).ToArray());
    }

    private void ClearBookmarks(object sender, RoutedEventArgs e)
    {
        active?.Bookmarks.Clear();
        RefreshBookmarkMargin();
        HideSearchResults();
        Status.Text = "Bookmarks cleared.";
    }

    private EditorResult ResultAt(int offset, int length)
    {
        var line = Editor.Document.GetLineByOffset(offset);
        string snippet = Editor.Document.GetText(line.Offset, Math.Min(line.Length, 140)).Trim();
        return new(offset, length, $"{line.LineNumber:N0}   {snippet}");
    }

    private void ShowResults(string title, IReadOnlyList<EditorResult> results)
    {
        Results.ItemsSource = results;
        ResultsTitle.Text = title;
        ResultsPane.Visibility = Visibility.Visible;
    }

    private void HideResults(object sender, RoutedEventArgs e) => HideSearchResults();

    private void HideSearchResults()
    {
        emptyMatchOffset = null;
        ResultsPane.Visibility = Visibility.Collapsed;
        if (Results.ItemsSource != null) Results.ItemsSource = null;
    }

    private void ResultKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ActivateResult();
    }

    private void OpenResult(object sender, MouseButtonEventArgs e) => ActivateResult();

    private void ActivateResult()
    {
        if (Results.SelectedItem is not EditorResult result) return;
        SelectText(result.Offset, result.Length);
        Editor.Focus();
    }

    private sealed record EditorResult(int Offset, int Length, string Label);
}
