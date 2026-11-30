using System.Globalization;
using System.Text;
using System.Windows;
using LinqCode.Abstractions.Ai;

namespace LinqCode.UI.Results;

// 内联修改提案：到达时按文档过滤、展示 diff、接受写回、拒绝丢弃。
// 只展示属于当前文档的提案（_documentId 比对），切回旧标签不会看到别人的修改。
public partial class AiChatPanel
{
    private void OnProposalReady(object? sender, AiEditProposal proposal)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.InvokeAsync(() => ShowProposal(proposal));
            return;
        }

        ShowProposal(proposal);
    }

    private void ShowProposal(AiEditProposal proposal)
    {
        // 每个标签各有一份结果面板：只展示属于当前文档的提案，切回旧标签不会看到别人的修改。
        if (_documentId is { Length: > 0 } documentId &&
            proposal.DocumentId.Length > 0 &&
            !string.Equals(documentId, proposal.DocumentId, StringComparison.Ordinal))
        {
            return;
        }

        _proposal = proposal;
        ProposalTitle.Text = string.Format(
            CultureInfo.CurrentCulture,
            _proposalFormat,
            proposal.Hunks.Count);
        var diff = new StringBuilder();
        foreach (var hunk in proposal.Hunks.Take(10))
        {
            diff.Append("@@ -").Append(hunk.OldStart).Append(',').Append(hunk.OldLength)
                .Append(" +").Append(hunk.NewStart).Append(',').Append(hunk.NewLength)
                .AppendLine(" @@");
            foreach (var line in hunk.OldText.Split('\n').Where(line => line.Length > 0))
            {
                diff.Append('-').AppendLine(line);
            }

            foreach (var line in hunk.NewText.Split('\n').Where(line => line.Length > 0))
            {
                diff.Append('+').AppendLine(line);
            }
        }

        ProposalDiff.Text = diff.ToString();
        ProposalPanel.Visibility = Visibility.Visible;
        UpdateButtons();
    }

    private async void OnAcceptClick(object sender, RoutedEventArgs e)
    {
        if (_edits is null || _proposal is null)
        {
            return;
        }

        var result = await _edits.AcceptAsync(_proposal, CancellationToken.None).ConfigureAwait(true);
        if (result.Applied)
        {
            AddTimelineLine(L("Dialog.AI.Applied", "Proposal applied."), AccentBrush);
        }
        else
        {
            AddErrorLine(L("Dialog.AI.Stale", "The document changed; regenerate the proposal."));
        }

        ClearProposal();
    }

    private void OnRejectClick(object sender, RoutedEventArgs e)
    {
        if (_edits is not null && _proposal is not null)
        {
            _edits.Reject(_proposal);
        }

        ClearProposal();
    }

    private void ClearProposal()
    {
        _proposal = null;
        ProposalPanel.Visibility = Visibility.Collapsed;
        UpdateButtons();
    }
}