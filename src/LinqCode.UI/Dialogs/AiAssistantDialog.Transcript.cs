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
    /// <summary>清空对话区与相关的流式状态；正文与历史必须一起清，否则重发会重复上一轮。</summary>
    private void ClearTranscript()
    {
        _history.Clear();
        TranscriptDocument.Blocks.Clear();
        _assistantParagraph = null;
        _reasoningParagraph = null;
        _assistantText = new StringBuilder();
        ResetStreamBuffers();
        _lastUserMessage = null;
        RetryButton.Visibility = Visibility.Collapsed;
        StatusText.Text = string.Empty;
        AddWelcome();
    }

    private void RenderSession(AiChatSession session)
    {
        _history.Clear();
        TranscriptDocument.Blocks.Clear();
        _assistantParagraph = null;
        _reasoningParagraph = null;
        _assistantText = new StringBuilder();
        ResetStreamBuffers();
        _lastUserMessage = null;
        RetryButton.Visibility = Visibility.Collapsed;
        StatusText.Text = string.Empty;
        foreach (var turn in session.Turns)
        {
            if (string.Equals(turn.Role, "user", StringComparison.Ordinal))
            {
                AddUserMessage(turn.Content);
                _history.Add(new AiChatMessage("user", turn.Content));
            }
            else
            {
                RenderAssistantMessage(turn.Content);
                _history.Add(new AiChatMessage("assistant", turn.Content));
            }
        }

        if (_history.Count > MaxHistory)
        {
            _history.RemoveRange(0, _history.Count - MaxHistory);
        }

        ScrollToEnd();
    }

    private void RenderAssistantMessage(string text)
    {
        TranscriptDocument.Blocks.Add(new Paragraph(new Run(L("Dialog.AI.Assistant", "Assistant")))
        {
            Margin = new Thickness(0, 8, 0, 2),
            FontWeight = FontWeights.SemiBold,
            Foreground = AccentBrush,
        });
        var placeholder = new Paragraph(new Run(text)) { Margin = new Thickness(0, 2, 0, 8) };
        TranscriptDocument.Blocks.Add(placeholder);
        AiMarkdownRenderer.Replace(TranscriptDocument, placeholder, text);
    }

    private void AddWelcome()
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 8) };
        paragraph.Inlines.Add(new Run(L("Dialog.AI.Welcome", "Ask about the current script, schema, or samples."))
        {
            Foreground = MutedBrush,
            FontStyle = FontStyles.Italic,
        });
        TranscriptDocument.Blocks.Add(paragraph);
    }

    private void AddUserMessage(string message)
    {
        var label = new Paragraph(new Run(L("Dialog.AI.You", "You")))
        {
            Margin = new Thickness(0, 8, 0, 2),
            FontWeight = FontWeights.SemiBold,
            Foreground = AccentBrush,
        };
        var body = new Paragraph(new Run(message))
        {
            Margin = new Thickness(0, 0, 0, 6),
            Padding = new Thickness(8, 6, 8, 6),
            Background = SubtleBrush,
        };
        TranscriptDocument.Blocks.Add(label);
        TranscriptDocument.Blocks.Add(body);
        ScrollToEnd();
    }

    private void AddTimelineLine(string text, Brush brush)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            Margin = new Thickness(0, 2, 0, 2),
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11.5,
            Foreground = brush,
        };
        TranscriptDocument.Blocks.Add(paragraph);
        ScrollToEnd();
    }

    private void AddErrorLine(string text)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            Margin = new Thickness(0, 4, 0, 4),
            Foreground = ErrorBrush,
        };
        TranscriptDocument.Blocks.Add(paragraph);
        ScrollToEnd();
    }

    private void ScrollToEnd() => TranscriptView.ScrollToEnd();
}
