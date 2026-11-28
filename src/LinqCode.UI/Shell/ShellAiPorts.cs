using System.IO;
using System.Windows;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Storage;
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
        var tab = TabProvider?.Invoke() ?? throw new InvalidOperationException("没有打开的脚本");
        var apply = ApplyText ?? throw new InvalidOperationException("脚本工作区未初始化");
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
            return new AiScriptRunResult(false, "当前宿主不支持脚本执行。");
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            return await dispatcher.InvokeAsync(() => handler(cancellationToken)).Task.Unwrap();
        }

        return await handler(cancellationToken);
    }
}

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

/// <summary>只读脚本与示例库；标签页访问回到 UI 线程，示例路径限制在 samples 目录内。</summary>
public sealed class ShellAiScriptLibrary : IAiScriptLibrary
{
    private const int MaxSampleBytes = 256 * 1024;

    internal Func<IReadOnlyList<AiOpenDocument>>? DocumentsProvider { get; set; }

    internal Func<string, string?>? DocumentReader { get; set; }

    internal Func<string>? SamplesDirectoryProvider { get; set; }

    public async Task<IReadOnlyList<AiOpenDocument>> ListOpenDocumentsAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var provider = DocumentsProvider;
        if (provider is null)
        {
            return [];
        }

        var dispatcher = Application.Current?.Dispatcher;
        return dispatcher is not null && !dispatcher.CheckAccess()
            ? await dispatcher.InvokeAsync(provider)
            : provider();
    }

    public async Task<string?> ReadDocumentAsync(
        string documentId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reader = DocumentReader;
        if (reader is null)
        {
            return null;
        }

        var dispatcher = Application.Current?.Dispatcher;
        return dispatcher is not null && !dispatcher.CheckAccess()
            ? await dispatcher.InvokeAsync(() => reader(documentId))
            : reader(documentId);
    }

    public Task<IReadOnlyList<AiSampleInfo>> SearchSamplesAsync(
        string query,
        CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<AiSampleInfo>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = SamplesDirectoryProvider?.Invoke();
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                return [];
            }

            var results = new List<AiSampleInfo>();
            foreach (var path in EnumerateSampleFiles(root!).Take(2_000))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length > MaxSampleBytes)
                    {
                        continue;
                    }

                    var name = Path.GetFileNameWithoutExtension(path);
                    if (!string.IsNullOrWhiteSpace(query) &&
                        !name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                        !File.ReadAllText(path).Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    results.Add(new AiSampleInfo(
                        Path.GetRelativePath(root, path),
                        path,
                        info.Length));
                    if (results.Count >= 20)
                    {
                        break;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            return results;
        }, cancellationToken);

    public Task<string?> ReadSampleAsync(string name, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = SamplesDirectoryProvider?.Invoke();
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var path = ResolveSamplePath(root, name);
            if (path is null)
            {
                return null;
            }

            var info = new FileInfo(path);
            if (info.Length > MaxSampleBytes)
            {
                return null;
            }

            return File.ReadAllText(path);
        }, cancellationToken);

    private static IEnumerable<string> EnumerateSampleFiles(string root)
    {
        foreach (var path in Directory.EnumerateFiles(root, "*.linq", SearchOption.AllDirectories)
                     .Concat(Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)))
        {
            var relative = Path.GetRelativePath(root, path);
            if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(part => string.Equals(part, "plugins", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            yield return path;
        }
    }

    private static string? ResolveSamplePath(string root, string name)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, name));
        if (candidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(candidate) &&
            !PathSafety.IsReparsePoint(candidate))
        {
            return candidate;
        }

        var fileName = Path.GetFileName(name);
        foreach (var path in EnumerateSampleFiles(root))
        {
            if (string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    Path.GetFileNameWithoutExtension(path),
                    fileName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return PathSafety.IsReparsePoint(path) ? null : path;
            }
        }

        return null;
    }

}

/// <summary>把当前连接的 Schema 摘要提供给 AI；默认只列根节点，指定表时才展开列。</summary>
public sealed class ShellAiSchemaAccessor : IAiSchemaAccessor, IDisposable
{
    private readonly SchemaLoader _loader;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ShellAiSchemaAccessor(SchemaLoader loader)
    {
        _loader = loader ?? throw new ArgumentNullException(nameof(loader));
    }

    internal Func<ConnectionInfo?>? ConnectionProvider { get; set; }

    public async Task<string> GetSummaryAsync(string? table, CancellationToken cancellationToken)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            return await dispatcher.InvokeAsync(() => GetSummaryCoreAsync(table, cancellationToken))
                .Task.Unwrap();
        }

        return await GetSummaryCoreAsync(table, cancellationToken);
    }

    private async Task<string> GetSummaryCoreAsync(string? table, CancellationToken cancellationToken)
    {
        var connection = ConnectionProvider?.Invoke();
        if (connection is null)
        {
            return "当前没有选择连接。";
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var roots = await _loader.LoadRootAsync(connection, cancellationToken);
            var text = new System.Text.StringBuilder();
            if (!string.IsNullOrWhiteSpace(table))
            {
                var target = roots.FirstOrDefault(node =>
                    node.Kind is SchemaNodeKind.Table or SchemaNodeKind.View &&
                    node.Name.Contains(table, StringComparison.OrdinalIgnoreCase));
                if (target is null)
                {
                    return $"未找到表或视图：{table}";
                }

                var children = await _loader.LoadChildrenAsync(connection, target, cancellationToken);
                text.Append(target.Kind).Append(' ').AppendLine(target.Name);
                foreach (var column in children.Where(node => node.Kind == SchemaNodeKind.Column))
                {
                    text.Append("  ").Append(column.Name);
                    if (!string.IsNullOrWhiteSpace(column.Detail))
                    {
                        text.Append(" : ").Append(column.Detail);
                    }

                    text.AppendLine();
                }

                return text.ToString();
            }

            text.AppendLine($"Connection: {connection.Name} ({connection.DriverId})");
            foreach (var node in roots.Take(200))
            {
                text.Append(node.Kind).Append(' ').AppendLine(node.Name);
            }

            return text.ToString();
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _gate.Dispose();
        GC.SuppressFinalize(this);
    }
}
/// <summary>
/// 惰性补全端口：窗口启动时就把它交给编辑器，真正请求补全时才去解析 AI 依赖。
/// </summary>
/// <remarks>
/// 组合根刻意用 Func 暴露 AI 服务（启动期不建依赖），编辑器又需要一个固定实例；
/// 这层薄的转发把两者接上，失败（未注册/未配置）统一返回 null。
/// </remarks>
internal sealed class LazyAiInlineCompletion(Func<IAiInlineCompletion?> factory) : IAiInlineCompletion
{
    public Task<string?> CompleteAsync(
        AiInlineCompletionRequest request,
        CancellationToken cancellationToken) =>
        factory()?.CompleteAsync(request, cancellationToken)
        ?? Task.FromResult<string?>(null);
}
