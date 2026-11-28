using System.Windows;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Dialogs;

/// <summary>用系统 MessageBox 做最小审批：是=一次，否=拒绝，取消=本会话允许该工具。</summary>
public sealed class WpfAiApprovalPrompt : IAiApprovalPrompt
{
    public async Task<AiApprovalDecision> RequestAsync(
        AiApprovalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return AiApprovalDecision.Denied;
        }

        if (!dispatcher.CheckAccess())
        {
            return await dispatcher.InvokeAsync(() => Show(request)).Task;
        }

        return Show(request);
    }

    private static AiApprovalDecision Show(AiApprovalRequest request)
    {
        var title = LocalizationHub.Current?["Dialog.AI.ApprovalTitle"] ?? "AI approval required";
        var hint = LocalizationHub.Current?["Dialog.AI.ApprovalHint"] ??
            "Yes = allow once · No = deny · Cancel = allow for this session";
        var diff = request.Diff is { Length: > 2000 }
            ? request.Diff[..2000] + "\n…"
            : request.Diff ?? string.Empty;
        var message = $"{request.Summary}\n\n{diff}\n\n{hint}";
        var result = MessageBox.Show(
            Application.Current?.MainWindow,
            message,
            title,
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        return result switch
        {
            MessageBoxResult.Yes => AiApprovalDecision.Allowed,
            MessageBoxResult.Cancel => AiApprovalDecision.AllowedForSession,
            _ => AiApprovalDecision.Denied,
        };
    }
}