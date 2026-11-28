using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using LinqCode.Abstractions.Semantic;

namespace LinqCode.UI.Editor;

/// <summary>
/// 补全弹窗的生命周期：取候选 → 装模板 → 跟随输入更新高亮 → 右侧说明面板。
/// </summary>
/// <remarks>
/// 【关键取舍】沿用 AvalonEdit 的 <see cref="CompletionWindow"/>，而不是像 dnSpy 那样自绘整只弹窗。
/// 它已经处理了"贴着插入符定位、跟随滚动、Tab/Enter 提交、失焦关闭、按输入过滤"这些易错细节；
/// 我们只在上面补三件它没有的：分类图标 + 命中加粗的行模板、右侧说明面板、按语义上下文取候选。
/// </remarks>
internal sealed class CompletionController
{
    private readonly TextEditor _editor;
    private readonly Func<int, CompletionMode, CancellationToken, Task<IReadOnlyList<CompletionItem>>> _fetch;

    private CancellationTokenSource? _cts;
    private CompletionWindow? _window;
    private Popup? _description;
    private List<CompletionRow> _rows = [];

    public CompletionController(
        TextEditor editor,
        Func<int, CompletionMode, CancellationToken, Task<IReadOnlyList<CompletionItem>>> fetch)
    {
        _editor = editor;
        _fetch = fetch;
    }

    public bool IsOpen => _window is not null;

    public async Task OpenAsync(CompletionMode mode = CompletionMode.Auto)
    {
        if (IsOpen || _editor.IsReadOnly || !_editor.TextArea.IsKeyboardFocusWithin)
        {
            return;
        }

        _cts?.Cancel();
        _cts?.Dispose();
        var cts = new CancellationTokenSource();
        _cts = cts;

        var caret = _editor.CaretOffset;
        IReadOnlyList<CompletionItem> items;
        try
        {
            items = await _fetch(caret, mode, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            return;
        }

        // 取候选期间用户可能又打字、换行或切走了，任何一个都让这次结果作废。
        if (cts.IsCancellationRequested || IsOpen || _editor.CaretOffset != caret || items.Count == 0)
        {
            return;
        }

        Show(items, caret);
    }

    /// <summary>用户继续输入时，把"命中的那一段"跟着更新（AvalonEdit 只负责过滤，不管加粗）。</summary>
    public void RefreshMatch()
    {
        if (_window is not { } window)
        {
            return;
        }

        var caret = _editor.CaretOffset;
        var start = window.StartOffset;
        if (caret < start || caret > _editor.Document.TextLength)
        {
            return;
        }

        var prefix = _editor.Document.GetText(start, caret - start);
        foreach (var row in _rows)
        {
            row.UpdatePrefix(prefix);
        }
    }

    public void Close()
    {
        CloseDescription();
        if (_window is { } window)
        {
            _window = null;
            window.Close();
        }
    }

    /// <summary>卸载时调用：取消在途请求并关掉弹窗（不实现 IDisposable，避免宿主控件被迫带上释放语义）。</summary>
    public void Shutdown()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        Close();
    }

    private void Show(IReadOnlyList<CompletionItem> items, int caret)
    {
        var prefixStart = items[0].ReplacementStart;
        var prefix = prefixStart >= 0 && caret >= prefixStart
            ? _editor.Document.GetText(prefixStart, caret - prefixStart)
            : string.Empty;

        var window = new CompletionWindow(_editor.TextArea)
        {
            StartOffset = prefixStart,
            EndOffset = caret,
            CloseWhenCaretAtBeginning = true,
            Width = 470,
            MaxHeight = 268,
        };

        // IsFiltering=true 让 AvalonEdit 按输入子串即时过滤（不重新问语义服务，零延迟）。
        window.CompletionList.IsFiltering = true;
        window.CompletionList.Background = CompletionVisuals.Resolve("CompletionPopupBackgroundBrush", Brushes.White);
        window.CompletionList.Foreground = CompletionVisuals.Resolve("ForegroundBrush", Brushes.Black);
        window.CompletionList.BorderBrush = CompletionVisuals.Resolve("CompletionPopupBorderBrush", Brushes.Gray);
        window.CompletionList.BorderThickness = new Thickness(1);

        if (_editor.TryFindResource("CompletionRowTemplate") is DataTemplate template)
        {
            window.CompletionList.ListBox.ItemTemplate = template;
        }

        if (_editor.TryFindResource("CompletionRowContainerStyle") is Style containerStyle)
        {
            window.CompletionList.ListBox.ItemContainerStyle = containerStyle;
        }

        _rows = new List<CompletionRow>(items.Count);
        foreach (var item in items)
        {
            var row = new CompletionRow(item, _rows.Count);
            row.UpdatePrefix(prefix);
            _rows.Add(row);
            window.CompletionList.CompletionData.Add(row);
        }

        window.CompletionList.SelectionChanged += OnSelectionChanged;
        window.Closed += OnWindowClosed;

        _window = window;
        window.Show();

        if (prefix.Length > 0)
        {
            window.CompletionList.SelectItem(prefix);
        }

        if (_rows.Count > 0 && window.CompletionList.SelectedItem is null)
        {
            window.CompletionList.SelectedItem = _rows[0];
        }

        ShowDescription(window.CompletionList.SelectedItem as CompletionRow);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        CloseDescription();
        if (_window is { } window)
        {
            window.CompletionList.SelectionChanged -= OnSelectionChanged;
            window.Closed -= OnWindowClosed;
        }

        _window = null;
        _rows = [];
    }

    private void OnSelectionChanged(object? sender, EventArgs e) =>
        ShowDescription(_window?.CompletionList.SelectedItem as CompletionRow);

    /// <summary>右侧说明面板：签名 + 分类/重载数/返回类型 + XML 摘要。</summary>
    private void ShowDescription(CompletionRow? row)
    {
        CloseDescription();
        if (row is null || _window is null || row.Description is not UIElement content)
        {
            return;
        }

        var border = new Border
        {
            Background = CompletionVisuals.Resolve("CompletionPopupBackgroundBrush", Brushes.White),
            BorderBrush = CompletionVisuals.Resolve("CompletionPopupBorderBrush", Brushes.Gray),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 9),
            Child = content,
        };

        _description = new Popup
        {
            PlacementTarget = _window,
            Placement = PlacementMode.Right,
            HorizontalOffset = 4,
            AllowsTransparency = true,
            StaysOpen = true,
            Child = border,
            IsOpen = true,
        };
    }

    private void CloseDescription()
    {
        if (_description is null)
        {
            return;
        }

        _description.IsOpen = false;
        _description.Child = null;
        _description = null;
    }
}
