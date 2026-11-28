using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class AiAssistantDialog
{
    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
        {
            StatusText.Text = L("Dialog.AI.Unavailable", "AI module is not available.");
            return;
        }

        new AiSettingsDialog(_settings) { Owner = this }.ShowDialog();
    }

    private void OnSkillsClick(object sender, RoutedEventArgs e)
    {
        if (_skills is null)
        {
            StatusText.Text = L("Dialog.AI.Unavailable", "AI module is not available.");
            return;
        }

        new AiSkillsDialog(_skills) { Owner = this }.ShowDialog();
    }

    private void OnMemoryClick(object sender, RoutedEventArgs e)
    {
        if (_memory is null)
        {
            StatusText.Text = L("Dialog.AI.Unavailable", "AI module is not available.");
            return;
        }

        new AiMemoryDialog(_memory) { Owner = this }.ShowDialog();
    }

    private void OnMcpClick(object sender, RoutedEventArgs e) => OpenMcpDialog();

    /// <summary>MCP 管理入口；没有配置端口时只提示不可用，不开空对话框。</summary>
    private void OpenMcpDialog()
    {
        if (_mcpSettings is null)
        {
            StatusText.Text = L("Dialog.AI.Unavailable", "AI module is not available.");
            return;
        }

        new AiMcpDialog(_mcpSettings, _mcp) { Owner = this }.ShowDialog();
    }

    private void UpdateButtons()
    {
        SendButton.IsEnabled = !_busy && !string.IsNullOrWhiteSpace(InputBox.Text);
        CancelButton.IsEnabled = _busy;
        AcceptButton.IsEnabled = !_busy && _proposal is not null;
        RejectButton.IsEnabled = !_busy && _proposal is not null;
        InputBox.IsEnabled = !_busy;
        BusyBar.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        UpdateSessionButtons();
    }

    private static string Truncate(string text, int limit) =>
        text.Length <= limit ? text : text[..limit] + "…";

    private Brush AccentBrush => FindBrush("AccentBrush", Brushes.SteelBlue);

    private Brush MutedBrush => FindBrush("MutedForegroundBrush", Brushes.Gray);

    private Brush ErrorBrush => FindBrush("ErrorBrush", Brushes.IndianRed);

    private Brush SubtleBrush => FindBrush("AccentSubtleBrush", Brushes.Transparent);

    private Brush FindBrush(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;
}
