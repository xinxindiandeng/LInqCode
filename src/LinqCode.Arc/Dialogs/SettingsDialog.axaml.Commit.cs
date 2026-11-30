using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Settings;
using LinqCode.Core.Settings;

namespace LinqCode.Arc.Dialogs;

public partial class SettingsDialog : Window
{
    // 提交：逐项取控件值 → 校验 → 报错高亮 → 状态栏。三者共用同一个错误显示约定。
    /// <summary>把界面上的值收进草稿、校验、写回绑定器；失败时留在弹窗并标红对应的行。</summary>
    private bool Commit()
    {
        // 数字框只在提交时读文本：边打字边解析会把「1.」这种中间态判成错误。
        foreach (var pair in _numberBoxes)
        {
            var error = _editor.SetNumber(pair.Key, pair.Value.Text);
            ShowRowError(pair.Key, error);
            if (error is not null)
            {
                SetStatus(_editor.ErrorText(error), error: true);
                return false;
            }
        }

        if (!_editor.TryApply(out var changed, out var errorKey))
        {
            SetStatus(errorKey is null ? string.Empty : _editor.ErrorText(errorKey), error: true);
            return false;
        }

        if (changed.Count > 0)
        {
            Applied?.Invoke(this, Preferences);
        }

        SetStatus(
            _editor.RestartRequired
                ? _editor.Resolve("Settings.Dialog.RestartNote")
                : changed.Count > 0 ? _editor.Resolve("Settings.Dialog.Applied") : string.Empty,
            error: _editor.RestartRequired);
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
            block.IsVisible = false;
            block.Text = string.Empty;
            return;
        }

        block.Text = _editor.ErrorText(errorKey);
        block.IsVisible = true;
    }

    private void SetStatus(string text, bool error)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? Brush("ErrorBrush", Brushes.IndianRed)
            : Brush("MutedForegroundBrush", Brushes.Gray);
    }
}
