using System.IO;
using System.Windows;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Storage;
using LinqCode.UI.Schema;

namespace LinqCode.UI.Shell;

// 上下文提供者：把当前编辑器/连接状态打包给 AI。
/// <summary>汇总当前标签页的文档标识、选区、连接与上次运行摘要。</summary>
public sealed class ShellAiContextProvider : IAiContextProvider
{
    private readonly IScriptWorkspace _workspace;

    public ShellAiContextProvider(IScriptWorkspace workspace)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
    }

    internal Func<AiEditorSelection?>? SelectionProvider { get; set; }

    internal Func<ConnectionInfo?>? ConnectionProvider { get; set; }

    internal Func<string?>? LastRunSummaryProvider { get; set; }

    /// <summary>当前文档标题；会话持久化用它给历史列表一个可读的名字。</summary>
    internal Func<string?>? TitleProvider { get; set; }

    public async Task<AiContextSnapshot> GetSnapshotAsync(
        bool includeSelection,
        bool includeLastRun,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await OnUiThreadAsync(() => new AiContextSnapshot(
            _workspace.DocumentId,
            _workspace.Version,
            includeSelection ? SelectionProvider?.Invoke() : null,
            ConnectionProvider?.Invoke()?.Name,
            includeLastRun ? LastRunSummaryProvider?.Invoke() : null,
            TitleProvider?.Invoke()));
    }

    private static async Task<T> OnUiThreadAsync<T>(Func<T> action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            return await dispatcher.InvokeAsync(action);
        }

        return action();
    }
}
