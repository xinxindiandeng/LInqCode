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
    // 连接文件模型：只读需要的字段，避免把整个连接仓储拖进 CLI。
    private sealed class ConnectionFileDto
    {
        public List<ConnectionInfo>? Connections { get; set; }
    }
}
