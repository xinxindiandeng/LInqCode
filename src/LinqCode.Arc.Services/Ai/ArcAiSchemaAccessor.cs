using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Schema;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;

namespace LinqCode.Arc.Services.Ai;

/// <summary>当前连接的 Schema 摘要：默认列根节点，点名表时展开列。</summary>
public sealed class ArcAiSchemaAccessor : IAiSchemaAccessor
{
    private const int MaxRoots = 120;
    private const int MaxColumns = 200;

    private readonly Func<ArcDocument?> _current;
    private readonly ArcConnectionService _connections;
    private readonly ArcSchemaService _schema;

    public ArcAiSchemaAccessor(
        Func<ArcDocument?> current,
        ArcConnectionService connections,
        ArcSchemaService schema)
    {
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _schema = schema ?? throw new ArgumentNullException(nameof(schema));
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public async Task<string> GetSummaryAsync(string? table, CancellationToken cancellationToken)
    {
        var connection = _current()?.Connection ?? _connections.Connections.FirstOrDefault();
        if (connection is null)
        {
            return Loc("Ai.NoConnection", "当前没有选择连接。");
        }

        var roots = await _schema.LoadRootNodesAsync(connection, cancellationToken).ConfigureAwait(true);
        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(table))
        {
            var target = roots.FirstOrDefault(node =>
                node.Name.Contains(table, StringComparison.OrdinalIgnoreCase) &&
                node.Kind is SchemaNodeKind.Table or SchemaNodeKind.View);
            if (target is null)
            {
                return ArcLocalizationHub.Current?.Format("Ai.TableNotFound", connection.Name, table)
                    ?? $"连接 {connection.Name} 中未找到表或视图：{table}";
            }

            text.Append(target.Kind).Append(' ').AppendLine(target.Name);
            var columns = await _schema
                .LoadChildrenAsync(connection, target, cancellationToken)
                .ConfigureAwait(true);
            foreach (var column in columns.Take(MaxColumns))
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
        foreach (var root in roots.Take(MaxRoots))
        {
            text.Append(root.Kind).Append(' ').AppendLine(root.Name);
        }

        return text.ToString();
    }
}
