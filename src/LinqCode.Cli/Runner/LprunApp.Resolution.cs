using System.Text.Json;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.NuGet;
using LinqCode.Cli.ArgParsing;
using LinqCode.Cli.Output;
using LinqCode.Core.Queries;
using LinqCode.Drivers.EFCore;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Connections;
using LinqCode.Runtime.Execution;
using LinqCode.Runtime.NuGet;

namespace LinqCode.Cli.Runner;

public sealed partial class LprunApp : IDisposable
{
    // 查找：按名字或脚本头部声明找连接、把脚本参数解析成存在的绝对路径。
    private ConnectionInfo? FindConnection(string name) =>
        ReadConnections()?.FirstOrDefault(connection =>
            string.Equals(connection.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 按脚本头部保存的 <c>&lt;Connection&gt;</c> 找连接：先 ID 后显示名。
    /// </summary>
    /// <remarks>
    /// 匹配规则必须与 GUI 打开脚本时一致（<c>ConnectionCoordinator.Find</c>），
    /// 否则同一份 .linq 在界面里能连上、命令行却报找不到。
    /// </remarks>
    private ConnectionInfo? FindConnection(ConnectionHeader header)
    {
        var connections = ReadConnections();
        if (connections is null)
        {
            return null;
        }

        if (Guid.TryParse(header.Id, out var id))
        {
            var byId = connections.FirstOrDefault(connection => connection.Id == id);
            if (byId is not null)
            {
                return byId;
            }
        }

        return string.IsNullOrWhiteSpace(header.DisplayName)
            ? null
            : connections.FirstOrDefault(connection =>
                string.Equals(connection.Name, header.DisplayName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>读取连接清单；文件缺失、超大或不可读一律按「没有连接」处理。</summary>
    private List<ConnectionInfo>? ReadConnections()
    {
        if (!File.Exists(_connectionsPath))
        {
            return null;
        }

        // 预检大小，避免畸形/超大 connections.json 一次性读入内存；超限按「找不到连接」处理。
        FileInfo fileInfo;
        try
        {
            fileInfo = new FileInfo(_connectionsPath);
            if (fileInfo.Length > MaxConnectionsFileBytes)
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var file = JsonSerializer.Deserialize<ConnectionFileDto>(
            File.ReadAllText(_connectionsPath),
            ConnectionJsonOptions);

        return file?.Connections;
    }

    private static string? ResolveScriptPath(string script)
    {
        var candidates = new List<string> { script };
        if (!Path.HasExtension(script))
        {
            candidates.Add(script + ".linq");
        }

        var scriptsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "LINQPad Scripts");
        candidates.AddRange(candidates.ToArray().Select(candidate => Path.Combine(scriptsRoot, candidate)));

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }
}
