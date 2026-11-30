using System.Windows;
using System.Windows.Input;

namespace LinqCode.UI.Shell;

// 键盘入口：全局搜索框（Ctrl+Q）、Ctrl+F/H 唤查找条、F3 续找、F4 引用、Alt+←/→ 位置历史、Ctrl+Shift+Enter 跑选中。
public partial class MainWindow
{

    private void OnGlobalSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                viewModel.ShowCommandPalette(GlobalSearch.Text.Trim());
                e.Handled = true;
                break;
            case Key.Escape:
                GlobalSearch.Text = string.Empty;
                e.Handled = true;
                break;
        }
    }

    private void OnClearGlobalSearchClick(object sender, RoutedEventArgs e)
    {
        GlobalSearch.Text = string.Empty;
        GlobalSearch.Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Q && Keyboard.Modifiers == ModifierKeys.Control)
        {
            GlobalSearch.Focus();
            GlobalSearch.SelectAll();
            e.Handled = true;
            return;
        }

        // Ctrl+F 在编辑器外也要能唤出查找条；焦点在全局搜索框时不抢。
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control &&
            !ReferenceEquals(Keyboard.FocusedElement, GlobalSearch) &&
            FindActiveEditor() is { } editor)
        {
            editor.OpenFind();
            e.Handled = true;
            return;
        }

        // Ctrl+H：同一根查找条，额外展开替换行。
        if (e.Key == Key.H && Keyboard.Modifiers == ModifierKeys.Control &&
            !ReferenceEquals(Keyboard.FocusedElement, GlobalSearch) &&
            FindActiveEditor() is { } replaceEditor)
        {
            replaceEditor.OpenReplace();
            e.Handled = true;
            return;
        }

        // F3 / Shift+F3：查找条没开也能直接续找上一次的词（与 Arc 同口径）。
        if (e.Key == Key.F3 &&
            (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift) &&
            FindActiveEditor() is { } searchEditor)
        {
            if (Keyboard.Modifiers == ModifierKeys.Shift)
            {
                searchEditor.FindPreviousMatch();
            }
            else
            {
                searchEditor.FindNextMatch();
            }

            e.Handled = true;
            return;
        }

        // F4：引用和属性（参考实现的加速键；Ctrl+F 才是查找）。
        if (e.Key == Key.F4 && Keyboard.Modifiers == ModifierKeys.None && DataContext is MainViewModel shell)
        {
            if (shell.ReferencesCommand.CanExecute(null))
            {
                shell.ReferencesCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        // Alt+←/→：编辑器内的位置历史（转到定义、转到行都记过一笔）。
        if (e.Key is Key.Left or Key.Right &&
            Keyboard.Modifiers == ModifierKeys.Alt &&
            FindActiveEditor() is { } navigationEditor)
        {
            var moved = e.Key == Key.Left
                ? navigationEditor.NavigateBack()
                : navigationEditor.NavigateForward();
            if (moved)
            {
                e.Handled = true;
                return;
            }
        }

        // Ctrl+Shift+Enter：只跑选中的那段代码。
        if (e.Key == Key.Enter &&
            Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
            DataContext is MainViewModel selectionViewModel &&
            FindActiveEditor() is { } selectionEditor)
        {
            var selection = selectionEditor.GetSelectedText();
            if (!string.IsNullOrWhiteSpace(selection))
            {
                _ = selectionViewModel.RunSelectionAsync(selection);
                e.Handled = true;
                return;
            }
        }

        base.OnPreviewKeyDown(e);
    }
}