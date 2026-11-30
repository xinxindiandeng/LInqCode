using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LinqCode.UI.Dialogs;

namespace LinqCode.UI.Results;

// XAML 直接绑定的命令处理器（Click=/TextChanged=/KeyDown=）：名字不能改，改了界面就地失效。
// 全部只做转发与守卫，真正的活派给 SendAsync / 会话 / 提案那几片。
public partial class AiChatPanel
{
    private void OnInputTextChanged(object sender, TextChangedEventArgs e) => UpdateButtons();

    private async void OnSendClick(object sender, RoutedEventArgs e) =>
        await SendAsync(InputBox.Text.Trim(), addUserMessage: true).ConfigureAwait(true);

    private async void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers is not (ModifierKeys.Shift or ModifierKeys.Control))
        {
            e.Handled = true;
            await SendAsync(InputBox.Text.Trim(), addUserMessage: true).ConfigureAwait(true);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => _cancelActive?.Invoke();

    private async void OnRetryClick(object sender, RoutedEventArgs e)
    {
        if (_lastUserMessage is { Length: > 0 } message)
        {
            await SendAsync(message, addUserMessage: false).ConfigureAwait(true);
        }
    }

    private async void OnNewChatClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        ClearTranscript();
        if (_sessionController is { IsEnabled: true })
        {
            try
            {
                await _sessionController.ResetAsync(CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                SetStatus(exception.Message);
            }
        }
    }

    private void OnOpenAssistantClick(object sender, RoutedEventArgs e) =>
        OpenAssistantRequested?.Invoke(this, EventArgs.Empty);

    private async void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
        {
            SetStatus(L("Dialog.AI.Unavailable", "AI is not configured."));
            return;
        }

        new AiSettingsDialog(_settings) { Owner = Window.GetWindow(this) }.ShowDialog();
        await RefreshKeyStatusAsync().ConfigureAwait(true);
    }

    private void OnQuickPromptClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string action })
        {
            return;
        }

        Ask(action switch
        {
            "explain" => L("Results.Ai.Prompt.Explain", "Explain the latest run output."),
            "fix" => L("Results.Ai.Prompt.Fix", "Diagnose the latest error and suggest a fix."),
            "next" => L("Results.Ai.Prompt.Next", "Suggest the next query to validate."),
            _ => string.Empty,
        });
    }
}