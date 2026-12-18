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

// 结构访问与惰性行内补全：两者都是对内核服务的薄适配。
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
            return LocalizationHub.Current?["Ai.NoConnection"] ?? "当前没有选择连接。";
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
                    return LocalizationHub.Current?.Format("Ai.TableNotFound", connection.Name, table)
                        ?? $"连接 {connection.Name} 中未找到表或视图：{table}";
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
