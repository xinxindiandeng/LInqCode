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
    private Paragraph AddStreamingParagraph()
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 8) };
        TranscriptDocument.Blocks.Add(paragraph);
        return paragraph;
    }

    /// <summary>流式 delta 合并：40ms 内的 token 只改一次 FlowDocument 并滚一次，
    /// 避免逐 token Inlines.Add 引发的长回答重排卡顿。</summary>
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
            TranscriptDocument.Blocks.Add(paragraph);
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
