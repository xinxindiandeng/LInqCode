using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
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
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl 本身也是一次"悬停状态变化"：按住的那一刻提示要亮，松开要灭。
        // 这个键不参与下面的手势分发，处理完直接返回。
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            RefreshNavigationAffordance();
            return;
        }

        // 多光标激活时先接管 Esc/退格/删除/回车：否则它们只会作用在主光标上。
        if (TryHandleMultiKey(e))
        {
            e.Handled = true;
            return;
        }

        // 幽灵文本可见时，Tab 接受、Esc 丢弃必须优先于其它手势（否则 Tab 会退化成缩进）。
        if (_aiCompletionPopup.IsOpen)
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

        if (CompletionGesture.Matches(this, e))
        {
            e.Handled = true;
            ShowCompletion();
        }
        else if (InlineCompletionGesture.Matches(this, e))
        {
            e.Handled = true;
            RequestAiCompletion();
        }
        else if (TryMoveSignature(e))
        {
            // 已由参数提示接管，不再往下走。
        }
        else if (MenuShortcutMatches(e))
        {
            ApplyMenuShortcut(e);
        }
        else if (e.Key == Key.Escape)
        {
            // 用户按 Esc 就是"别烦我"：这个词剩下的部分不再自动弹，换词/换行后才恢复。
            _suppressAutoCompletion = true;
            _parameterTimer.Stop();
            _parameterHint.Hide();
        }
        else if (FormatGesture.Matches(this, e))
        {
            e.Handled = true;
            _ = FormatAsync();
        }
        else if (RenameGesture.Matches(this, e))
        {
            e.Handled = true;
            _ = RenameAsync();
        }
        else if (e.Key == Key.OemPeriod && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            _ = ShowCodeFixesAsync();
        }
        else if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            InsertSnippet();
        }
        else if (e.Key == Key.K && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            SurroundWithSnippet();
        }
        else if (TryHandleBookmarkShortcut(e))
        {
            // 书签快捷键已消费，不再往下走。
            e.Handled = true;
        }
        else if (e.Key == Key.F12 && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            e.Handled = true;
            _ = FindReferencesAsync();
        }
        else if (e.Key == Key.M && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = GoToMemberAsync();
        }
        else if (e.Key == Key.OemCloseBrackets && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            GoToMatchingBracket();
        }
        else if (e.Key == Key.F8 && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            e.Handled = true;
            _ = GoToPreviousErrorAsync();
        }
        else if ((e.Key == Key.Down || e.Key == Key.Up)
                 && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = (e.Key == Key.Down ? GoToNextMemberAsync() : GoToPreviousMemberAsync());
        }
        else if (e.Key == Key.F8 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _ = GoToNextErrorAsync();
        }
        else if (e.Key == Key.F12 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _ = GoToDefinitionAsync();
        }
        else if (e.Key == Key.I && Keyboard.Modifiers == ModifierKeys.Control)
        {
            // VS 里 Ctrl+K, Ctrl+I 是"快速信息"；这里压成一个组合键，少一次按键。
            e.Handled = true;
            _ = ShowQuickInfoAsync();
        }
        else if (e.Key == Key.F9 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            ToggleBreakpoint(EditorBox.TextArea.Caret.Line);
        }
    }

    /// <summary>松开 Ctrl：提示立刻消失（否则会一直挂着，看上去像"选中了"）。</summary>
    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            RefreshNavigationAffordance();
        }
    }

    /// <summary>
    /// <c>↑/↓</c> 切换参数提示里的重载。
    /// </summary>
    /// <remarks>
    /// 补全列表打开时必须让位：那时 <c>↑/↓</c> 是"在候选名字里上下走"，抢过来会让补全完全不能选。
    /// 参数提示本身不抢焦点（Popup 是 <see cref="Popup.StaysOpen"/> 的独立窗口），按键照常落到编辑器，
    /// 所以这里必须显式 <c>Handled</c>，否则插入符会同时上下移动，浮层又会因位置变化而刷新。
    /// </remarks>
    private bool TryMoveSignature(KeyEventArgs e)
    {
        if (_completion.IsOpen || !_parameterHint.IsOpen)
        {
            return false;
        }

        var delta = e.Key switch
        {
            Key.Up => -1,
            Key.Down => 1,
            _ => 0,
        };

        if (delta == 0 || !_parameterHint.TryMove(delta))
        {
            return false;
        }

        e.Handled = true;
        return true;
    }

    /// <summary>Ctrl+点击：dnSpy / VS 里最顺手的"看定义"手势，比记 F12 更自然。</summary>
    /// <remarks>
    /// 必须吃掉这次按下事件，否则 AvalonEdit 会接着执行"开始新的文本选择"，
    /// 刚跳过去的选中区间立刻被拖拽状态覆盖。
    /// </remarks>
    private void OnEditorPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || SemanticService is null)
        {
            return;
        }

        var position = EditorBox.GetPositionFromPoint(e.GetPosition(EditorBox));
        if (position is null)
        {
            return;
        }

        EditorBox.CaretOffset = EditorBox.Document.GetOffset(position.Value.Location);
        e.Handled = true;
        _ = GoToDefinitionAsync();
    }

    /// <summary>鼠标侧键：后退键回到上一处，前进键重放；与 Alt+←/→ 共用同一份位置历史。</summary>
    private void OnEditorPreviewMouseDownSideButton(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton is not (MouseButton.XButton1 or MouseButton.XButton2))
        {
            return;
        }

        // 吃掉按下事件：否则 AvalonEdit 会顺带把光标挪到指针处，导航落点立刻被覆盖。
        e.Handled = true;
        if (e.ChangedButton == MouseButton.XButton1)
        {
            NavigateBack();
        }
        else
        {
            NavigateForward();
        }
    }

}
