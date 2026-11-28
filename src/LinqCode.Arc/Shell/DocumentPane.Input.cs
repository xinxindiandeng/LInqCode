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
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Editor;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Layout;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            _ = InsertSnippetAsync();
            return;
        }

        if (e.Key == Key.K && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            e.Handled = true;
            _ = SurroundWithSnippetAsync();
            return;
        }

        if (TryHandleMultiKey(e) || TryHandleBookmarkShortcut(e))
        {
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ AI 内联补全
    // 幽灵文本叠在插入符处，Tab 接受、Esc 丢弃；请求走 ArcDocument.InlineCompletion 端口。

    /// <summary>隧道阶段先于编辑器消费按键：Tab/Esc 只在建议可见时拦截，Ctrl+Alt+Space 发起请求。</summary>
    private void OnEditorTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (_pendingAiCompletion is not null)
        {
            if (e.Key == Key.Tab)
            {
                e.Handled = true;
                AcceptAiCompletion();
                return;
            }

            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HideAiCompletion();
                return;
            }
        }

        if (e.Key == Key.Space && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Alt))
        {
            e.Handled = true;
            RequestAiCompletion();
        }
    }

}
