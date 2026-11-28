using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        // 文本一变，旧建议的位置与内容都可能失效：直接丢弃。
        HideAiCompletion();
        _snapshot = null;
        UpdatePlaceholder();
        ScheduleFolding();

        // 内容变了，命中位置必然要重算；排到输入之后再做，避免在文档变更通知里改标记集合。
        if (FindBar.Visibility == Visibility.Visible)
        {
            Dispatcher.BeginInvoke(() => RefreshSearch(selectCurrent: false), DispatcherPriority.Background);
        }

        if (_updating)
        {
            return;
        }

        _updating = true;
        SetCurrentValue(TextProperty, EditorBox.Text);
        _updating = false;
        ScheduleDiagnostics();
    }

    private void OnTextDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        // 区间是绝对偏移，编辑后必然失准，宁可清掉也不要指错地方。
        _spanHighlight.Clear();
        _parameterHighlight.Clear();
        _navigationLink.Clear();

        // 文档变短后，越界的书签不再有行可画；顺手在停手时收缩，避免边栏残留幽灵标记。
        if (!_bookmarks.IsEmpty)
        {
            _bookmarks.Trim(EditorBox.Document.LineCount);
            RefreshBookmarkMargin();
        }

        // 普通编辑（不是多光标批量编辑）之后偏移全失效：多选区直接收掉，与 VS Code 的观感一致。
        if (!_applyingMulti && _multi.Ranges.Count > 0)
        {
            _multi.Clear();
            RefreshMultiHighlights();
        }
        DocumentChanged?.Invoke(this, e);
        if (_updating)
        {
            return;
        }

        _completion.RefreshMatch();
        ScheduleParameterHint();

        var inserted = e.InsertedText.Text;
        var isSingleChar = e.RemovalLength == 0 && inserted.Length == 1;
        var character = isSingleChar ? inserted[0] : '\0';

        if (isSingleChar && character == '.')
        {
            // 点号是一眼可见的"我要成员列表"信号，立刻弹，不等防抖。
            _completionTimer.Stop();
            Dispatcher.BeginInvoke(() => _ = _completion.OpenAsync(), DispatcherPriority.Background);
            return;
        }

        if (!isSingleChar || !IsIdentifierChar(character))
        {
            _completionTimer.Stop();
            _suppressAutoCompletion = false;
            return;
        }

        if (character == '@' || _completion.IsOpen || _suppressAutoCompletion)
        {
            return;
        }

        // 打字自动弹窗走 120ms 防抖：连续输入时只在词首问一次语义服务。
        _completionTimer.Stop();
        _completionTimer.Start();
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_' || value == '@';

    private void OnCompletionTimerTick(object? sender, EventArgs e)
    {
        _completionTimer.Stop();
        if (_completion.IsOpen || EditorBox.IsReadOnly)
        {
            return;
        }

        // 注释/字符串里打字不打扰；显式 Ctrl+Space 仍然可以（那时由语义服务给空结果兜底）。
        if (_contextIndex.IsInCommentOrString(EditorBox.CaretOffset))
        {
            return;
        }

        _ = _completion.OpenAsync();
    }

    /// <summary>把语义服务的补全结果交给控制器；没有语言服务时返回空表（弹窗不会出现）。</summary>
    private async Task<IReadOnlyList<CompletionItem>> FetchCompletionsAsync(
        int caret,
        CompletionMode mode,
        CancellationToken cancellationToken)
    {
        var service = SemanticService;
        if (service is null)
        {
            return Array.Empty<CompletionItem>();
        }

        try
        {
            return await service.GetCompletionsAsync(Snapshot, caret, cancellationToken, mode).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<CompletionItem>();
        }
        catch (Exception)
        {
            // 语言服务挂了不能影响输入。
            return Array.Empty<CompletionItem>();
        }
    }

    /// <summary>
    /// 参数提示的防抖调度：<c>(</c>、<c>,</c>、实参里的标识符、插入符移动都会走这里。
    /// </summary>
    /// <remarks>
    /// 140 ms 比补全的 120 ms 稍长：补全先弹是常态（用户先选名字再填参），
    /// 提示晚一点出现能避开"补全刚弹出、参数提示立刻把它挤开"的抖动。
    /// </remarks>
    private void ScheduleParameterHint()
    {
        if (_updating)
        {
            return;
        }

        _parameterTimer.Stop();
        _parameterTimer.Start();
    }

    private void OnParameterTimerTick(object? sender, EventArgs e)
    {
        _parameterTimer.Stop();

        // 补全弹窗在时让位：两只浮层同时挂在插入符下方会互相遮挡。
        if (_completion.IsOpen || EditorBox.IsReadOnly)
        {
            _parameterHint.Hide();
            return;
        }

        if (_contextIndex.IsInCommentOrString(EditorBox.CaretOffset))
        {
            _parameterHint.Hide();
            return;
        }

        _ = _parameterHint.RefreshAsync();
    }

    /// <summary>取参数提示；没有语言服务或服务出错时返回空表（浮层不出现）。</summary>
    private async Task<SignatureHelp> FetchSignatureHelpAsync(int caret, CancellationToken cancellationToken)
    {
        var service = SemanticService;
        if (service is null)
        {
            return SignatureHelp.Empty;
        }

        try
        {
            return await service.GetSignatureHelpAsync(Snapshot, caret, cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return SignatureHelp.Empty;
        }
        catch (Exception)
        {
            return SignatureHelp.Empty;
        }
    }

    /// <summary>滚动时收起参数提示：浮层相对 TextView 定位，滚动后就会跑到错误的行上。</summary>
    /// <summary>
    /// 滚动后两只覆盖层都要收：参数提示是相对 TextView 定位的浮层（会悬在错位置）；
    /// "可跳转"下划线是按绝对偏移画的，滚过一屏之后指针底下的已经不是那段文字了。
    /// </summary>
    private void OnScrollOffsetChanged(object? sender, EventArgs e)
    {
        _parameterHint.Hide();
        ClearNavigationAffordance();
        // 快速信息浮层同样锚在 TextView 上：滚过一屏后它指向的已经不是光标下那个词了。
        CloseQuickInfo();
        // 幽灵文本锚在插入符坐标上，滚动后位置不再对应光标。
        HideAiCompletion();
    }

}
