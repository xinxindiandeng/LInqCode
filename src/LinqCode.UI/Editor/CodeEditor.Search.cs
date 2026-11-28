using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Queries;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    /// <summary>Ctrl+F：打开查找条。已经打开时只把焦点送回输入框（并保留替换行的展开状态）。</summary>
    public void OpenFind()
    {
        if (FindBar.Visibility == Visibility.Visible)
        {
            FindBar.FocusQuery();
            return;
        }

        FindBar.Open(false, SelectedSingleLineText());
        RefreshSearch(selectCurrent: true);
    }

    /// <summary>Ctrl+H：打开查找条并展开替换行。选中单个词时直接带进来，省一次输入。</summary>
    public void OpenReplace()
    {
        FindBar.Open(true, SelectedSingleLineText(), seedFromSelection: true);
        RefreshSearch(selectCurrent: true);
        FindBar.FocusReplace();
    }

    public void CloseFind()
    {
        FindBar.Close();
        _currentMatch = null;
        ClearSearchMarkers();
    }

    public void FindNextMatch() => StepSearch(forward: true);

    public void FindPreviousMatch() => StepSearch(forward: false);

    /// <summary>"替换全部"也走公开入口，供菜单/命令面板直接调用。</summary>
    public void ReplaceAllMatches()
    {
        if (FindBar.Visibility != Visibility.Visible || string.IsNullOrEmpty(FindBar.Query))
        {
            return;
        }

        var result = TextSearch.ReplaceAll(EditorBox.Text, FindBar.Query, FindBar.Replacement, FindBar.Options);
        if (result.Count == 0)
        {
            FindBar.ShowMatchStatus(0, 0);
            return;
        }

        ReplaceWholeDocument(result.Text);
        FindBar.ShowStatus(LocalizationHub.Current?.Format("Find.ReplacedCount", result.Count)
            ?? $"Replaced {result.Count}");
        RefreshSearch(selectCurrent: false);
    }

    /// <summary>
    /// 重新统计命中并刷新高亮。<paramref name="selectCurrent"/> 为真时把当前命中同步到选区
    /// （打开查找条、切换选项时用）；编辑后只重画高亮，不抢用户光标。
    /// </summary>
    private void RefreshSearch(bool selectCurrent)
    {
        if (FindBar.Visibility != Visibility.Visible)
        {
            return;
        }

        var query = FindBar.Query;
        ClearSearchMarkers();
        if (string.IsNullOrEmpty(query))
        {
            _currentMatch = null;
            FindBar.ShowStatus(null);
            return;
        }

        var matches = TextSearch.FindAll(EditorBox.Text, query, FindBar.Options);
        if (matches.Count == 0)
        {
            _currentMatch = null;
            FindBar.ShowMatchStatus(0, 0);
            return;
        }

        // 光标已经在某处命中里就保留它，否则取光标之后的第一处：这样「改完一处再回车」是连续的。
        _currentMatch = FindMatchAt(matches, EditorBox.SelectionStart)
            ?? TextSearch.FindNext(EditorBox.Text, EditorBox.SelectionStart, query, FindBar.Options);

        HighlightMatches(matches, _currentMatch);
        FindBar.ShowMatchStatus(IndexOf(matches, _currentMatch) + 1, matches.Count);

        if (selectCurrent && _currentMatch is { } current)
        {
            SelectMatch(current);
        }
    }

    /// <summary>F3/Shift+F3/回车：在命中之间前后跳，越界绕回。</summary>
    private void StepSearch(bool forward)
    {
        if (FindBar.Visibility != Visibility.Visible)
        {
            OpenFind();
            return;
        }

        var query = FindBar.Query;
        if (string.IsNullOrEmpty(query))
        {
            FindBar.FocusQuery();
            return;
        }

        var matches = TextSearch.FindAll(EditorBox.Text, query, FindBar.Options);
        if (matches.Count == 0)
        {
            FindBar.ShowMatchStatus(0, 0);
            return;
        }

        var index = IndexOf(matches, _currentMatch);
        var next = index < 0
            ? (forward ? 0 : matches.Count - 1)
            : (forward ? (index + 1) % matches.Count : (index - 1 + matches.Count) % matches.Count);

        _currentMatch = matches[next];
        HighlightMatches(matches, _currentMatch);
        FindBar.ShowMatchStatus(next + 1, matches.Count);
        SelectMatch(_currentMatch.Value);
    }

    /// <summary>替换当前这一处，然后自动跳到下一处（与 LINQPad 的连按回车一致）。</summary>
    private void ReplaceCurrentMatch()
    {
        var query = FindBar.Query;
        if (string.IsNullOrEmpty(query))
        {
            FindBar.FocusQuery();
            return;
        }

        var matches = TextSearch.FindAll(EditorBox.Text, query, FindBar.Options);
        if (matches.Count == 0)
        {
            FindBar.ShowMatchStatus(0, 0);
            return;
        }

        // 选区不在命中上时先跳过去：只按「替换」不先查找，得到的是「替换光标处那一处」。
        var match = FindMatchAt(matches, EditorBox.SelectionStart);
        if (match is null)
        {
            StepSearch(forward: true);
            return;
        }

        var replacement = FindBar.Replacement;
        var offset = match.Value.Offset;
        EditorBox.Document.UndoStack.StartUndoGroup();
        try
        {
            EditorBox.Document.Replace(offset, match.Value.Length, replacement);
        }
        finally
        {
            EditorBox.Document.UndoStack.EndUndoGroup();
        }

        // 替换后从插入点之后继续找，避免无限替换同一处。
        EditorBox.Select(offset + replacement.Length, 0);
        RefreshSearch(selectCurrent: false);
        StepSearch(forward: true);
    }

    /// <summary>整篇替换放在一个撤销组里：Ctrl+Z 一次回到替换前，而不是撤 50 次。</summary>
    private void ReplaceWholeDocument(string text)
    {
        var document = EditorBox.Document;
        document.UndoStack.StartUndoGroup();
        try
        {
            if (!string.Equals(document.Text, text, StringComparison.Ordinal))
            {
                document.Text = text;
            }
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }
    }

    /// <summary>选区只有一行且非空白时当作查找词种子。</summary>
    private string? SelectedSingleLineText()
    {
        var selected = EditorBox.SelectedText;
        if (string.IsNullOrWhiteSpace(selected) || selected.Length > 200)
        {
            return null;
        }

        return selected.Contains('\n') ? null : selected;
    }

    private static TextMatch? FindMatchAt(IReadOnlyList<TextMatch> matches, int offset)
    {
        foreach (var match in matches)
        {
            if (offset >= match.Offset && offset <= match.End)
            {
                return match;
            }
        }

        return null;
    }

    private static int IndexOf(IReadOnlyList<TextMatch> matches, TextMatch? match)
    {
        if (match is not { } target)
        {
            return -1;
        }

        for (var i = 0; i < matches.Count; i++)
        {
            if (matches[i].Offset == target.Offset && matches[i].Length == target.Length)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 命中数上万时逐条建标记会把滚动拖死，所以只画前 <see cref="MaxHighlightedMatches"/> 处；
    /// 状态栏仍显示真实总数，不制造"只剩 1000 处"的错觉。
    /// </summary>
    private const int MaxHighlightedMatches = 1000;

    private void HighlightMatches(IReadOnlyList<TextMatch> matches, TextMatch? current)
    {
        ClearSearchMarkers();
        var limit = Math.Min(matches.Count, MaxHighlightedMatches);
        for (var i = 0; i < limit; i++)
        {
            var match = matches[i];
            var isCurrent = current is { } c && c.Offset == match.Offset && c.Length == match.Length;
            _markerService.Create(
                match.Offset,
                match.Length,
                isCurrent ? TextMarkerType.SearchMatchCurrent : TextMarkerType.SearchMatch);
        }
    }

    private void ClearSearchMarkers() =>
        _markerService.RemoveAll(m => m.MarkerType is TextMarkerType.SearchMatch or TextMarkerType.SearchMatchCurrent);

    private void SelectMatch(TextMatch match)
    {
        EditorBox.Select(match.Offset, match.Length);
        var line = EditorBox.Document.GetLineByOffset(match.Offset).LineNumber;
        EditorBox.ScrollToLine(line);
    }

}
