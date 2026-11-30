using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Core.Settings;
using LinqCode.Localization;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;
using WpfGrid = System.Windows.Controls.Grid;

namespace LinqCode.UI.Dialogs;

public partial class SettingsDialog : Window
{
    // 提交：逐项取控件值 → 校验 → 错误高亮。错误显示约定只在这里定义。
    /// <summary>把界面上的值收进草稿、校验、写回绑定器。校验失败时停在弹窗里并标红对应的行。</summary>
    private bool Commit()
    {
        // 数字框的文本只在「提交」时读取：边打字边解析会把「1.」这种中间态当错误，
        // 也会让「8.9」在失焦前后给出两个不同的值。
        foreach (var pair in _numberBoxes)
        {
            var error = _editor.SetNumber(pair.Key, pair.Value.Text);
            ShowRowError(pair.Key, error);
            if (error is not null)
            {
                StatusText.Foreground = ErrorBrush();
                StatusText.Text = _editor.ErrorText(error);
                return false;
            }
        }

        if (!_editor.TryApply(out var changed, out var errorKey))
        {
            StatusText.Foreground = ErrorBrush();
            StatusText.Text = errorKey is null ? string.Empty : _editor.ErrorText(errorKey);
            return false;
        }

        if (changed.Count > 0)
        {
            Applied?.Invoke(this, Preferences);
        }

        StatusText.Foreground = _editor.RestartRequired ? ErrorBrush() : MutedBrush();
        StatusText.Text = _editor.RestartRequired
            ? _editor.Resolve("Settings.Dialog.RestartNote")
            : changed.Count > 0 ? _editor.Resolve("Settings.Dialog.Applied") : string.Empty;

        // 应用后按钮仍然可用：继续改继续点，不必关掉弹窗。
        return true;
    }

    private void ShowRowError(string key, string? errorKey)
    {
        if (!_rowErrors.TryGetValue(key, out var block))
        {
            return;
        }

        if (errorKey is null)
        {
            block.Visibility = Visibility.Collapsed;
            block.Text = string.Empty;
            return;
        }

        block.Text = _editor.ErrorText(errorKey);
        block.Visibility = Visibility.Visible;
    }
}
