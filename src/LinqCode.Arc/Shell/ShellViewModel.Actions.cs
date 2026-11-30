using System.ComponentModel;
using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Updates;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Instructions;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Arc.Services.Settings;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;

namespace LinqCode.Arc.Shell;

public sealed partial class ShellViewModel : ObservableObject
{
    // 动作：开脚本/开样例、显示资源管理器、刷 schema、手动 GC、跑插件命令。
    public void ShowAiPanel()
    {
        if (Documents.ActiveDocument is not { } document)
        {
            return;
        }

        Settings.IsResultsVisible = true;
        document.Output.SelectAiTab();
    }

    /// <summary>清掉 Schema 缓存并按当前连接列表重建根节点。</summary>
    public void RefreshSchema() => Schema?.Invalidate();

    private void RaiseSchemaEmptyChanged()
    {
        RaisePropertyChanged(nameof(ShowSchemaEmpty));
        RaisePropertyChanged(nameof(ShowSchemaNotEmpty));
    }

    private void TriggerGc()
    {
        var before = GC.GetTotalMemory(forceFullCollection: false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var after = GC.GetTotalMemory(forceFullCollection: true);

        Documents.SelectedDocument?.ReportStatus(
            ArcLocalizationHub.Current?.Format("Status.GcDoneMb", before / 1048576.0, after / 1048576.0)
            ?? string.Create(CultureInfo.InvariantCulture, $"GC 完成：{before / 1048576.0:F1} MB → {after / 1048576.0:F1} MB"));
    }

    private void ShowExplorer(bool showSamples)
    {
        IsSamples = showSamples;
        Settings.IsExplorerVisible = true;
    }

    /// <summary>「我的脚本」页签下且没有脚本时显示空态提示；切到示例页签就不该再提脚本目录。</summary>
    public bool ShowScriptsEmpty => IsMyScripts && !Explorer.HasScripts;

    /// <summary>把一个脚本文件打开成新标签。读不出来就返回 null，界面据此提示。</summary>
    public ArcDocument? OpenScript(ExploredScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var code = Explorer.ReadScript(script);
        return code is null ? null : Documents.NewDocument(code);
    }

    /// <summary>把示例文件打开成新标签；双击分类目录时只展开/收起。</summary>
    public ArcDocument? OpenSample(ArcSampleNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Sample is not { } sample)
        {
            node.IsExpanded = !node.IsExpanded;
            return null;
        }

        ArcDocument document;
        try
        {
            document = sample.FilePath is { } path
                ? Documents.OpenFile(path)
                : Documents.NewDocument(sample.Code);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // 没有文件服务（离屏验收）或文件已被移走时，退回内存里的示例正文。
            document = Documents.NewDocument(sample.Code);
        }

        if (sample.Language is { } language)
        {
            document.Language = language;
        }

        if (document.IsSqlQuery &&
            Connections?.FindByName(ArcConnectionService.SampleConnectionName) is { } connection)
        {
            document.Connection = connection;
        }

        return document;
    }

    /// <summary>执行一条插件命令，作用在当前标签上。插件不存在或未启用时静默跳过。</summary>
    public Task RunPluginAsync(ArcPluginCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.CanRun
            ? Plugins.ExecuteAsync(command.Id, Documents.ActiveDocument, cancellationToken)
            : Task.CompletedTask;
    }
}
