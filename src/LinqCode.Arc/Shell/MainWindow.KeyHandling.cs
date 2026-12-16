using Avalonia.Input;
using Avalonia.Interactivity;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    // ------------------------------------------------------------------ 文件

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Alt))
        {
            if (e.Key == Key.I)
            {
                e.Handled = true;
                ShowInstructionAssistant();
                return;
            }

            if (e.Key == Key.A)
            {
                e.Handled = true;
                _shell?.ShowAiPanel();
                return;
            }
        }

        if (e.Key == Key.Q && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            GlobalSearch.Focus();
            GlobalSearch.SelectAll();
            return;
        }

        if (e.Key == Key.R && e.KeyModifiers == (KeyModifiers.Shift | KeyModifiers.Alt))
        {
            e.Handled = true;
            OnReflectInILSpyClick(this, new RoutedEventArgs());
            return;
        }

        if (e.Key == Key.P && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            e.Handled = true;
            ShowCommandPalette();
            return;
        }

        // 调试/运行键在隧道阶段处理：编辑器可能吃掉普通按键，但 F5/F9/F10/F11 必须全局生效。
        if (e.Key == Key.F5)
        {
            switch (e.KeyModifiers)
            {
                case KeyModifiers.Alt:
                    e.Handled = true;
                    _ = StartDebugAsync();
                    return;
                case KeyModifiers.Shift:
                    e.Handled = true;
                    _ = StopDebugOrRunAsync();
                    return;
                case KeyModifiers.None:
                    e.Handled = true;
                    RunOrContinue();
                    return;
            }
        }

        if (e.Key == Key.F12 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = (ActiveDocumentPane()?.GoToDefinitionAsync() ?? Task.CompletedTask);
            return;
        }

        if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = (ActiveDocumentPane()?.GoToRenameAsync() ?? Task.CompletedTask);
            return;
        }

        if (e.Key == Key.F9 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            ToggleBreakpointAtCaret();
            return;
        }

        // Ctrl+Shift+F10 必须排在 Ctrl+F10 前面：否则 Ctrl+F10 的分支先命中，设置下一语句永远进不来。
        if (e.Key == Key.F10 && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            e.Handled = true;
            SetNextStatement();
            return;
        }

        // Ctrl+F10 必须排在 F10 前面判断：单步只看无修饰键，带修饰的组合键不能被它吃掉。
        if (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            RunToCursor();
            return;
        }

        if (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            if (_shell?.Documents.SelectedDocument is { Debug.CanStep: true } document)
            {
                _ = document.Debug.StepOverAsync();
            }

            return;
        }

        if (e.Key == Key.F11)
        {
            if (e.KeyModifiers == KeyModifiers.None
                && _shell?.Documents.SelectedDocument is { Debug.CanStep: true } into)
            {
                e.Handled = true;
                _ = into.Debug.StepIntoAsync();
                return;
            }

            if (e.KeyModifiers == KeyModifiers.Shift
                && _shell?.Documents.SelectedDocument is { Debug.CanStep: true } outOf)
            {
                e.Handled = true;
                _ = outOf.Debug.StepOutAsync();
                return;
            }
        }

        if (e.Key == Key.F3 && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            e.Handled = true;
            ActiveDocumentPane()?.FindNext(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }

        // F4 是参考实现里的「引用和属性」加速键（Ctrl+F 才是查找），菜单上写的也是 F4。
        if (e.Key == Key.F4 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            OnReferencesClick(this, new RoutedEventArgs());
            return;
        }

        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Up or Key.Down)
        {
            e.Handled = true;
            ActiveDocumentPane()?.MoveSelectedLines(e.Key == Key.Up ? -1 : 1);
            return;
        }

        if (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Alt)
        {
            e.Handled = true;
            ActiveDocumentPane()?.AddNextOccurrence();
            return;
        }

        if (e.Key == Key.D && e.KeyModifiers == (KeyModifiers.Alt | KeyModifiers.Shift))
        {
            e.Handled = true;
            ActiveDocumentPane()?.MoveLastCursorToNext();
            return;
        }

        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            var pane = ActiveDocumentPane();
            if (e.Key == Key.Left)
            {
                pane?.NavigateBack();
            }
            else
            {
                pane?.NavigateForward();
            }

            return;
        }

        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.O:
                e.Handled = true;
                _ = OpenViaDialogAsync();
                break;
            case Key.S:
                e.Handled = true;
                _ = SaveSelectedAsync(saveAs: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                break;
            case Key.F when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                e.Handled = true;
                _ = (ActiveDocumentPane()?.FormatDocumentAsync() ?? Task.CompletedTask);
                break;
            case Key.F:
                if (IsGlobalSearchFocused())
                {
                    break;
                }

                e.Handled = true;
                ActiveDocumentPane()?.OpenFind();
                break;
            case Key.H:
                if (IsGlobalSearchFocused())
                {
                    break;
                }

                e.Handled = true;
                ActiveDocumentPane()?.OpenReplace();
                break;
            case Key.I:
                e.Handled = true;
                _ = (ActiveDocumentPane()?.ShowQuickInfoAsync() ?? Task.CompletedTask);
                break;
            case Key.Space:
                e.Handled = true;
                ActiveDocumentPane()?.ShowCompletion();
                break;
            case Key.G:
                e.Handled = true;
                _ = GoToLineAsync();
                break;
            case Key.Enter when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                e.Handled = true;
                _ = (ActiveDocumentPane()?.RunSelectionAsync() ?? Task.CompletedTask);
                break;
            case Key.D:
                e.Handled = true;
                ActiveDocumentPane()?.DuplicateSelectedLines();
                break;
            case Key.B:
                e.Handled = true;
                ActiveDocumentPane()?.BracifyLines();
                break;
            case Key.L when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                e.Handled = true;
                ActiveDocumentPane()?.AddAllOccurrences();
                break;
            case Key.U:
                e.Handled = true;
                ActiveDocumentPane()?.RemoveLastCursor();
                break;
            case Key.Oem2:
                e.Handled = true;
                ActiveDocumentPane()?.ToggleComment();
                break;
            case Key.OemPlus:
                e.Handled = true;
                _shell?.IncreaseFontSizeCommand.Execute(null);
                break;
            case Key.OemMinus:
                e.Handled = true;
                _shell?.DecreaseFontSizeCommand.Execute(null);
                break;
            case Key.D0:
                e.Handled = true;
                _shell?.ResetFontSizeCommand.Execute(null);
                break;
            case Key.OemComma:
                e.Handled = true;
                OpenSettings(null);
                break;
        }
    }

}
