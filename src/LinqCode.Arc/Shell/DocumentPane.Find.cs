using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Editor;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Layout;
using LinqCode.Core.Text;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    // ------------------------------------------------------------------ 查找与替换
    // 命中判定走内核 LinqCode.Core.Text.TextSearch，与 WPF 前端共用同一份实现；
    // 这里只负责把偏移换算成选区、滚动与高亮。

    /// <summary>Ctrl+F：打开查找条；已打开时只把焦点送回输入框。</summary>
    public void OpenFind()
    {
        if (FindBar.IsVisible)
        {
            FindBox.Focus();
            return;
        }

        FindBar.IsVisible = true;
        ReplaceRow.IsVisible = false;
        ReplaceButton.IsVisible = false;
        ReplaceAllButton.IsVisible = false;
        SeedFindBox(overwrite: true);
        FindBox.Focus();
        InvalidateEditorLayout();
        RefreshSearch(selectCurrent: true);
    }

    /// <summary>Ctrl+H：同一根查找条，额外展开替换行；选中单个词时直接带进来。</summary>
    public void OpenReplace()
    {
        var seed = SelectedSingleLineText();
        FindBar.IsVisible = true;
        ReplaceRow.IsVisible = true;
        ReplaceButton.IsVisible = true;
        ReplaceAllButton.IsVisible = true;
        SeedFindBox(overwrite: seed is not null);
        FindBox.Focus();
        InvalidateEditorLayout();
        RefreshSearch(selectCurrent: true);
        ReplaceBox.Focus();
    }

    public void CloseFind()
    {
        FindBar.IsVisible = false;
        _currentMatch = null;
        _matches = [];
        _searchRenderer?.Clear();
        InvalidateEditorLayout();
        EditorBox.Focus();
    }

    /// <summary>F3 / Shift+F3：在命中之间前后跳，越界绕回；查找条没开时先开条。</summary>
    public void FindNext(bool forward)
    {
        if (!FindBar.IsVisible)
        {
            OpenFind();
            return;
        }

        if (string.IsNullOrEmpty(FindBox.Text))
        {
            FindBox.Focus();
            return;
        }

        var matches = TextSearch.FindAll(EditorBox.Text, FindBox.Text, CurrentOptions());
        if (matches.Count == 0)
        {
            _matches = [];
            _currentMatch = null;
            _searchRenderer?.Clear();
            SetFindStatus(ArcLocalizationHub.Current?["Find.NoMatches"] ?? "未找到匹配项", error: true);
            return;
        }

        var index = IndexOf(matches, _currentMatch);
        var next = index < 0
            ? (forward ? 0 : matches.Count - 1)
            : (forward ? (index + 1) % matches.Count : (index - 1 + matches.Count) % matches.Count);

        _matches = matches;
        _currentMatch = matches[next];
        _searchRenderer?.SetMatches(VisibleMatches(matches), _currentMatch);
        SetFindStatus(
            ArcLocalizationHub.Current?.Format("Find.MatchCount", next + 1, matches.Count)
            ?? $"{next + 1} / {matches.Count}");
        SelectMatch(_currentMatch.Value);
    }

    /// <summary>重新统计命中并刷新高亮；<paramref name="selectCurrent"/> 为真时把选区同步到当前命中。</summary>
    private void RefreshSearch(bool selectCurrent)
    {
        if (!FindBar.IsVisible)
        {
            return;
        }

        var query = FindBox.Text;
        if (string.IsNullOrEmpty(query))
        {
            _matches = [];
            _currentMatch = null;
            _searchRenderer?.Clear();
            SetFindStatus(null);
            return;
        }

        var matches = TextSearch.FindAll(EditorBox.Text, query, CurrentOptions());
        _matches = matches;
        if (matches.Count == 0)
        {
            _currentMatch = null;
            _searchRenderer?.Clear();
            SetFindStatus(ArcLocalizationHub.Current?["Find.NoMatches"] ?? "未找到匹配项", error: true);
            return;
        }

        // 光标还停在某处命中里就保留它，否则取光标之后的第一处：连续回车替换才连得上。
        _currentMatch = FindMatchAt(matches, EditorBox.SelectionStart)
            ?? TextSearch.FindNext(EditorBox.Text, EditorBox.SelectionStart, query, CurrentOptions());
        _searchRenderer?.SetMatches(VisibleMatches(matches), _currentMatch);
        SetFindStatus(ArcLocalizationHub.Current?.Format(
            "Find.MatchCount",
            Math.Clamp(IndexOf(matches, _currentMatch) + 1, 1, matches.Count),
            matches.Count) ?? $"{matches.Count}");

        if (selectCurrent && _currentMatch is { } current)
        {
            SelectMatch(current);
        }
    }

    /// <summary>替换当前这一处，然后自动跳到下一处。</summary>
    public void ReplaceCurrent()
    {
        var query = FindBox.Text;
        if (string.IsNullOrEmpty(query))
        {
            FindBox.Focus();
            return;
        }

        var matches = TextSearch.FindAll(EditorBox.Text, query, CurrentOptions());
        var match = FindMatchAt(matches, EditorBox.SelectionStart);
        if (match is null)
        {
            FindNext(forward: true);
            return;
        }

        var replacement = ReplaceBox.Text ?? string.Empty;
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

        // 从插入点之后继续找，避免反复替换同一处。
        EditorBox.Select(offset + replacement.Length, 0);
        RefreshSearch(selectCurrent: false);
        FindNext(forward: true);
    }

    /// <summary>整篇替换：一个撤销组，Ctrl+Z 一次回到替换前。</summary>
    public void ReplaceAll()
    {
        var query = FindBox.Text;
        if (string.IsNullOrEmpty(query))
        {
            FindBox.Focus();
            return;
        }

        var result = TextSearch.ReplaceAll(EditorBox.Text, query, ReplaceBox.Text, CurrentOptions());
        if (result.Count == 0)
        {
            SetFindStatus(ArcLocalizationHub.Current?["Find.NoMatches"] ?? "未找到匹配项", error: true);
            return;
        }

        var document = EditorBox.Document;
        document.UndoStack.StartUndoGroup();
        try
        {
            if (!string.Equals(document.Text, result.Text, StringComparison.Ordinal))
            {
                document.Text = result.Text;
            }
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        SetFindStatus(ArcLocalizationHub.Current?.Format("Find.ReplacedCount", result.Count)
            ?? $"已替换 {result.Count} 处");
        RefreshSearch(selectCurrent: false);
    }

    private TextSearchOptions CurrentOptions() => new(
        MatchCase: MatchCaseToggle.IsChecked == true,
        WholeWord: WholeWordToggle.IsChecked == true,
        UseRegex: RegexToggle.IsChecked == true);

    /// <summary>只画前 N 处：状态栏仍显示真实总数，不制造"只剩这些"的错觉。</summary>
    private static IReadOnlyList<TextMatch> VisibleMatches(IReadOnlyList<TextMatch> matches) =>
        matches.Count <= MaxHighlightedMatches ? matches : matches.Take(MaxHighlightedMatches).ToArray();

    /// <summary>选区只有一行且非空白时当作查找词种子。</summary>
    private string? SelectedSingleLineText()
    {
        var selected = EditorBox.SelectedText;
        if (string.IsNullOrWhiteSpace(selected) || selected.Length > 200 || selected.Contains('\n'))
        {
            return null;
        }

        return selected;
    }

    private void SeedFindBox(bool overwrite)
    {
        if (overwrite && SelectedSingleLineText() is { } seed)
        {
            FindBox.Text = seed;
        }

        FindBox.SelectAll();
    }

}
