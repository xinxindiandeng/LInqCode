using System.IO;
using System.Windows;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Storage;
using LinqCode.Localization;
using LinqCode.UI.Localization;
using LinqCode.UI.Schema;

namespace LinqCode.UI.Shell;

/// <summary>把当前标签页适配为 AI 端口；写操作回到 UI 线程并走 Code → MarkDirty。</summary>
public sealed class ShellScriptWorkspace : IScriptWorkspace
{
    internal Func<QueryTabViewModel?>? TabProvider { get; set; }

    internal Action<QueryTabViewModel, string>? ApplyText { get; set; }

    public DocumentSnapshot? Current =>
        TabProvider?.Invoke() is { } tab ? new DocumentSnapshot(tab.Document) : null;

    public string? DocumentId
    {
        get
        {
            var tab = TabProvider?.Invoke();
            return tab is null ? null : tab.FilePath ?? tab.QueryId;
        }
    }

    public int Version => TabProvider?.Invoke()?.Revision ?? 0;

    public string ContentHash => AiContentHash.Compute(TabProvider?.Invoke()?.Code ?? string.Empty);

    public event EventHandler? Changed;

    internal void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public async Task ApplyTextAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        var tab = TabProvider?.Invoke()
            ?? throw new InvalidOperationException(LocalizationHub.Current?["Ai.NoScript"] ?? "没有打开的脚本");
        var apply = ApplyText
            ?? throw new InvalidOperationException(LocalizationHub.Current?["Ai.WorkspaceNotInitialized"] ?? "脚本工作区未初始化");
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            await dispatcher.InvokeAsync(() => apply(tab, text));
            return;
        }

        apply(tab, text);
    }
}

/// <summary>复用 Shell 的运行编排执行当前脚本，并把结果块转成纯文本摘要。</summary>
public sealed class ShellScriptRunner : IAiScriptRunner
{
    internal Func<CancellationToken, Task<AiScriptRunResult>>? Handler { get; set; }

    public async Task<AiScriptRunResult> RunAsync(CancellationToken cancellationToken)
    {
        var handler = Handler;
        if (handler is null)
        {
            return new AiScriptRunResult(
                false,
                LocalizationHub.Current?["Ai.HostNoScriptRun"] ?? "当前宿主不支持脚本执行。");
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            return await dispatcher.InvokeAsync(() => handler(cancellationToken)).Task.Unwrap();
        }

        return await handler(cancellationToken);
    }
}
