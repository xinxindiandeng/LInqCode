using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Approval;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace LinqCode.AI.Mcp;

public sealed partial class AiMcpService : IAiMcpService, IAsyncDisposable
{
    // 内部条目：一台服务器的运行时状态（连接、工具、失败原因）与对外视图。
    /// <summary>单个服务器的运行时条目；状态字段可被任意线程并发读取，因此用内部锁保护。</summary>
    private sealed class RuntimeEntry
    {
        private readonly object _sync = new();
        private IMcpConnection? _connection;
        private AiMcpServerState _state = AiMcpServerState.Stopped;
        private string? _error;
        private IReadOnlyList<McpConnectionTool> _tools = [];

        public RuntimeEntry(AiMcpServerConfig config)
        {
            Config = config;
        }

        public AiMcpServerConfig Config { get; }

        public SemaphoreSlim ConnectGate { get; } = new(1, 1);

        public EntryView Read()
        {
            lock (_sync)
            {
                return new EntryView(_state, _error, _tools);
            }
        }

        public void MarkStarting()
        {
            lock (_sync)
            {
                _state = AiMcpServerState.Starting;
                _error = null;
            }
        }

        public void MarkReady(IMcpConnection connection, IReadOnlyList<McpConnectionTool> tools)
        {
            lock (_sync)
            {
                _connection = connection;
                _tools = tools;
                _state = AiMcpServerState.Ready;
                _error = null;
            }
        }

        public void MarkFailed(string error)
        {
            lock (_sync)
            {
                _state = AiMcpServerState.Failed;
                _error = error;
                _tools = [];
            }
        }

        /// <summary>清空状态并交出旧连接，由调用方在锁外释放。</summary>
        public IMcpConnection? Reset()
        {
            lock (_sync)
            {
                var connection = _connection;
                _connection = null;
                _tools = [];
                _state = AiMcpServerState.Stopped;
                _error = null;
                return connection;
            }
        }
    }

    private sealed record EntryView(
        AiMcpServerState State,
        string? Error,
        IReadOnlyList<McpConnectionTool> Tools);
}
