using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using LinqCode.UI.Dialogs;

namespace LinqCode.UI.Results;

// 流式渲染：增量文本先攒在 StringBuilder，按 50 ms 窗口合并刷进 RichTextBox，
// 否则每个 delta 都触发布局，长回答会明显卡顿。_assistantParagraph 是唯一写入目标。
public partial class AiChatPanel
{
    private void AddUserMessage(string message)
    {
        EmptyHint.Visibility = Visibility.Collapsed;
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
        AddTranscriptBlock(label);
        AddTranscriptBlock(body);
        ScrollToEnd();
    }

    private void RenderAssistantMessage(string text)
    {
        var label = new Paragraph(new Run(L("Dialog.AI.Assistant", "Assistant")))
        {
            Margin = new Thickness(0, 8, 0, 2),
            FontWeight = FontWeights.SemiBold,
            Foreground = AccentBrush,
        };
        var body = new Paragraph(new Run(text)) { Margin = new Thickness(0, 2, 0, 8) };
        AddTranscriptBlock(label);
        AddTranscriptBlock(body);
        AiMarkdownRenderer.Replace(TranscriptDocument, body, text);
    }

    private Paragraph AddStreamingParagraph()
    {
        EmptyHint.Visibility = Visibility.Collapsed;
        var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 8) };
        AddTranscriptBlock(paragraph);
        return paragraph;
    }

    /// <summary>流式 delta 合并：40ms 内的多个 token 只改一次 FlowDocument 并滚一次。
    /// 逐 token Inlines.Add + ScrollToEnd 会让长回答持续整段重排，UI 打字机效果卡顿。</summary>
    private void AppendStreaming(string text)
    {
        _streamPending.Append(text);
        if (Environment.TickCount64 - _lastStreamFlush >= 40)
        {
            FlushStreamBuffers();
        }
    }

    private void AppendReasoning(string text)
    {
        _reasonPending.Append(text);
        if (Environment.TickCount64 - _lastStreamFlush >= 40)
        {
            FlushStreamBuffers();
        }
    }

    private void FlushStreamBuffers()
    {
        _lastStreamFlush = Environment.TickCount64;
        var changed = false;
        if (_streamPending.Length > 0)
        {
            _assistantParagraph ??= AddStreamingParagraph();
            _assistantParagraph.Inlines.Add(new Run(_streamPending.ToString()));
            _streamPending.Clear();
            changed = true;
        }

        if (_reasonPending.Length > 0)
        {
            EnsureReasoningParagraph().Inlines.Add(new Run(_reasonPending.ToString()));
            _reasonPending.Clear();
            changed = true;
        }

        if (changed)
        {
            ScrollToEnd();
        }
    }

    private Paragraph EnsureReasoningParagraph()
    {
        if (_reasoningParagraph is not null)
        {
            return _reasoningParagraph;
        }

        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 4, 0, 4),
            FontStyle = FontStyles.Italic,
            Foreground = MutedBrush,
        };
        paragraph.Inlines.Add(new Run(L("Dialog.AI.Reasoning", "Reasoning") + ": "));
        if (_assistantParagraph is not null)
        {
            TranscriptDocument.Blocks.InsertBefore(_assistantParagraph, paragraph);
        }
        else
        {
            AddTranscriptBlock(paragraph);
        }

        _reasoningParagraph = paragraph;
        return paragraph;
    }

    private void ResetStreamBuffers()
    {
        _streamPending.Clear();
        _reasonPending.Clear();
        _lastStreamFlush = Environment.TickCount64;
    }

    private void RenderAssistantMarkdown()
    {
        if (_assistantParagraph is null)
        {
            return;
        }

        AiMarkdownRenderer.Replace(TranscriptDocument, _assistantParagraph, _assistantText.ToString());
        _assistantParagraph = null;
        ScrollToEnd();
    }
}