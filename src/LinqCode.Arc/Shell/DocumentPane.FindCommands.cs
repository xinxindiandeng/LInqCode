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

    private void SelectMatch(TextMatch match)
    {
        EditorBox.Select(match.Offset, match.Length);
        var line = EditorBox.Document.GetLineByOffset(match.Offset).LineNumber;
        EditorBox.ScrollToLine(line);
    }

    /// <summary>状态文字与配色：错误用 <c>ErrorBrush</c>，普通提示用弱化色。</summary>
    private void SetFindStatus(string? text, bool error = false)
    {
        FindStatus.Text = text ?? string.Empty;
        var key = error ? "ErrorBrush" : "MutedForegroundBrush";
        FindStatus.Foreground = Application.Current is { } app
            && app.TryFindResource(key, ActualThemeVariant, out var resource)
            && resource is IBrush brush
                ? brush
                : Brushes.Gray;
    }

    private void OnFindTextChanged(object? sender, TextChangedEventArgs e) => RefreshSearch(selectCurrent: false);

    private void OnFindOptionChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        RefreshSearch(selectCurrent: false);

    private void OnFindKeyDown(object? sender, KeyEventArgs e) => HandleFindKey(e, fromReplaceBox: false);

    private void OnReplaceKeyDown(object? sender, KeyEventArgs e) => HandleFindKey(e, fromReplaceBox: true);

    /// <summary>Enter 下一处 / Shift+Enter 上一处 / Esc 关闭；替换框里回车是"换掉这处再跳"。</summary>
    private void HandleFindKey(KeyEventArgs e, bool fromReplaceBox)
    {
        switch (e.Key)
        {
            case Key.Enter when fromReplaceBox:
                e.Handled = true;
                ReplaceCurrent();
                break;
            case Key.Enter:
                e.Handled = true;
                FindNext(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                break;
            case Key.Escape:
                e.Handled = true;
                CloseFind();
                break;
        }
    }

    private void OnFindNextClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => FindNext(forward: true);

    private void OnFindPreviousClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => FindNext(forward: false);

    private void OnReplaceClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ReplaceCurrent();

    private void OnReplaceAllClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ReplaceAll();

    private void OnFindCloseClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => CloseFind();

}
