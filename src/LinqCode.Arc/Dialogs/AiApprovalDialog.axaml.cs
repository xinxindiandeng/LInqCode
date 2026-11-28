using Avalonia.Controls;
using Avalonia.Interactivity;
using LinqCode.Abstractions.Ai;
using LinqCode.Arc.Localization;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>AI 写脚本/运行脚本前的确认；关窗按拒绝处理。</summary>
public partial class AiApprovalDialog : Window
{
    public AiApprovalDialog()
    {
        InitializeComponent();
    }

    public AiApprovalDialog(AiApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        InitializeComponent();

        TitleText.Text = Loc?[request.IsWrite ? "Dialog.AI.RequestWrite" : "Dialog.AI.RequestRun"]
            ?? (request.IsWrite ? "AI 请求修改脚本" : "AI 请求执行脚本");
        SummaryText.Text = $"{request.ToolName}：{request.Summary}";
        DetailText.Text = string.IsNullOrWhiteSpace(request.Diff)
            ? Loc?["Dialog.AI.NoDiff"] ?? "（没有提供差异内容）"
            : request.Diff;
    }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    private void OnAllowClick(object? sender, RoutedEventArgs e) =>
        Close(AiApprovalDecision.Allowed);

    private void OnAllowSessionClick(object? sender, RoutedEventArgs e) =>
        Close(AiApprovalDecision.AllowedForSession);
}
