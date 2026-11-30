using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace LinqCode.UI.Results;

// 记录区的基本构件与按钮状态：追加块、时间线、错误行、状态栏、可用性刷新、滚到底。
// AddTranscriptBlock 顺带做 200 块上限裁剪 + 自动滚动，所有追加都必须走它。
public partial class AiChatPanel
{
    /// <summary>
    /// 所有段落统一从这里追加：超过 MaxTranscriptBlocks 就淘汰最旧的，
    /// 但在途的回答/思考段落永不淘汰，避免流式过程中把正在写的段落删掉。
    /// </summary>
    private void AddTranscriptBlock(Block block)
    {
        TranscriptDocument.Blocks.Add(block);
        var blocks = TranscriptDocument.Blocks;
        while (blocks.Count > MaxTranscriptBlocks)
        {
            var oldest = blocks.First();
            if (ReferenceEquals(oldest, _assistantParagraph)
                || ReferenceEquals(oldest, _reasoningParagraph))
            {
                break;
            }

            blocks.Remove(oldest);
        }
    }

    private void AddTimelineLine(string text, Brush brush)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            Margin = new Thickness(0, 2, 0, 2),
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = brush,
        };
        AddTranscriptBlock(paragraph);
        ScrollToEnd();
    }

    private void AddErrorLine(string text)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            Margin = new Thickness(0, 4, 0, 4),
            Foreground = ErrorBrush,
        };
        AddTranscriptBlock(paragraph);
        ScrollToEnd();
    }

    private void SetStatus(string text)
    {
        StatusText.Text = text;
        StatusRow.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateButtons()
    {
        var available = _assistant is not null;
        SendButton.IsEnabled = available && !_busy && !string.IsNullOrWhiteSpace(InputBox.Text);
        CancelButton.IsEnabled = _busy;
        AcceptButton.IsEnabled = !_busy && _proposal is not null;
        RejectButton.IsEnabled = !_busy && _proposal is not null;
        RetryButton.IsEnabled = !_busy && _lastUserMessage is not null;
        InputBox.IsEnabled = available && !_busy;
        NewChatButton.IsEnabled = available && !_busy;
        SettingsButton.IsEnabled = _settings is not null;
    }

    private void ScrollToEnd() => TranscriptView.ScrollToEnd();
}