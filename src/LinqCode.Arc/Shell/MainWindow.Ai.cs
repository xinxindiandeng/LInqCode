using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Abstractions.Ai;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Queries;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    // ------------------------------------------------------------------ 选项

    private void OnInstructionAssistantClick(object? sender, RoutedEventArgs e) => ShowInstructionAssistant();

    private void ShowInstructionAssistant()
    {
        if (_shell?.Instructions is not { } instructions)
        {
            return;
        }

        new InstructionAssistantWindow(instructions).ShowDialog(this);
    }

    private void OnAiAssistantClick(object? sender, RoutedEventArgs e) => _shell?.ShowAiPanel();

    // A2/A3：把选中内容或整篇脚本组进提示词，复用既有 AI 面板，不新开执行/编辑通道。

    private void OnAiFixErrorClick(object? sender, RoutedEventArgs e)
    {
        var document = _shell?.Documents.ActiveDocument;
        if (document is null)
        {
            return;
        }

        var selection = ActiveDocumentPane()?.SelectedText;
        SendAiPrompt("Ai.Prompt.FixError", string.IsNullOrWhiteSpace(selection) ? document.Code : selection);
    }

    private void OnAiSqlToLinqClick(object? sender, RoutedEventArgs e)
    {
        var document = _shell?.Documents.ActiveDocument;
        if (document is null)
        {
            return;
        }

        var selection = ActiveDocumentPane()?.SelectedText;
        var sql = !string.IsNullOrWhiteSpace(selection)
            ? selection
            : document.Kind == QueryKind.Sql ? document.Code : document.ExecutedSql;
        SendAiPrompt("Ai.Prompt.SqlToLinq", sql);
    }

    private void OnAiLinqToSqlClick(object? sender, RoutedEventArgs e)
    {
        var document = _shell?.Documents.ActiveDocument;
        if (document is null)
        {
            return;
        }

        var selection = ActiveDocumentPane()?.SelectedText;
        SendAiPrompt("Ai.Prompt.LinqToSql", string.IsNullOrWhiteSpace(selection) ? document.Code : selection);
    }

    /// <summary>组好提示词后切到 AI 页、填入并提交；空内容在状态栏提示。</summary>
    private void SendAiPrompt(string key, string? payload)
    {
        if (_shell is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(payload))
        {
            _shell.Documents.ActiveDocument?.ReportStatus(
                ArcLocalizationHub.Current?["Ai.Status.NothingToSend"] ?? "没有可发送给 AI 的内容。");
            return;
        }

        _shell.ShowAiPanel();
        if (_shell.ActiveAiPanel is not { } panel)
        {
            return;
        }

        panel.Input = ArcLocalizationHub.Current?.Format(key, payload!) ?? payload!;
        _ = panel.SendAsync();
    }

    private async Task ShowAiSettingsAsync()
    {
        if (_shell?.Ai is not { } ai)
        {
            return;
        }

        await new AiSettingsDialog(ai).ShowDialog(this).ConfigureAwait(true);
        if (_shell.ActiveAiPanel is { } panel)
        {
            await panel.RefreshConfiguredAsync().ConfigureAwait(true);
        }
    }

    private async Task<AiApprovalDecision?> RequestAiApprovalAsync(AiApprovalRequest request) =>
        await new AiApprovalDialog(request)
            .ShowDialog<AiApprovalDecision?>(this)
            .ConfigureAwait(true);

}
