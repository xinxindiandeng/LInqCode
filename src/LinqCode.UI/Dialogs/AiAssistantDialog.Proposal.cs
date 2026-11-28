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
        _proposal = proposal;
        ProposalTitle.Text = string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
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

        var result = await _edits.AcceptAsync(_proposal, CancellationToken.None);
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
