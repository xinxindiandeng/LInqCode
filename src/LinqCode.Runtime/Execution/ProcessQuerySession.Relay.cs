using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using System.IO.Pipes;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Errors;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Protocol;
using LinqCode.Protocol.Messages;
using LinqCode.Protocol.Rpc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamJsonRpc;

namespace LinqCode.Runtime.Execution;

public sealed partial class ProcessQuerySession : IQuerySession
{
    // 结果转发器：把宿主推来的结果块转给外部 sink，并记住是否已有内容。
    private sealed class SinkRelay : IResultSink
    {
        // 回调线程读、UI 线程写，必须保证替换后的引用可见。
        private volatile IResultSink? _sink;

        public IResultSink? Sink
        {
            get => _sink;
            set => _sink = value;
        }

        public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken) =>
            _sink?.WriteAsync(chunk, cancellationToken) ?? Task.CompletedTask;

        public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken) =>
            _sink?.WriteStatusAsync(status, cancellationToken) ?? Task.CompletedTask;
    }
}
