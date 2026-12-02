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
    // 同时是反向通道的落点：宿主在脚本侧发起 Focus / Eval 时，通过 RPC 回调到这里。
    private sealed class SinkRelay : IResultSink, IControlCommandHost
    {
        // 回调线程读、UI 线程写，必须保证替换后的引用可见。
        private volatile IResultSink? _sink;

        private volatile IControlCommandHost? _commandHost;

        public IResultSink? Sink
        {
            get => _sink;
            set => _sink = value;
        }

        public IControlCommandHost? CommandHost
        {
            set => _commandHost = value;
        }

        public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken) =>
            _sink?.WriteAsync(chunk, cancellationToken) ?? Task.CompletedTask;

        /// <summary>宿主攒好的一批结果：整批转给界面 sink，由 sink 决定怎么合并开销。</summary>
        /// <remarks>
        /// 这里必须显式实现（而不是用接口默认实现）：宿主经 RPC 调用的是本类的公开方法，
        /// 默认接口方法不在类的反射方法表里，会被当成「远程方法不存在」。
        /// 必须转给 <see cref="IResultSink.WriteBatchAsync"/> 而不是逐块 WriteAsync ——
        /// 界面 sink 的批量实现（一次 Dispatcher 投递）才真正省掉每块一次线程唤醒。
        /// </remarks>
        public Task WriteBatchAsync(IReadOnlyList<ResultChunk> chunks, CancellationToken cancellationToken) =>
            _sink?.WriteBatchAsync(chunks, cancellationToken) ?? Task.CompletedTask;

        public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken) =>
            _sink?.WriteStatusAsync(status, cancellationToken) ?? Task.CompletedTask;

        /// <summary>
        /// 宿主发来的脚本命令：转给界面执行。
        /// </summary>
        /// <remarks>
        /// 【没注册执行者时返回失败而不是抛】宿主那边正有一条脚本线程在等这个结果。
        /// 抛异常会让它在 RPC 层变成一条冷冰冰的「远程调用失败」，脚本作者看不出
        /// 「是因为界面没接这条通道」；返回带原因的失败，才能一路传到脚本的异常消息里。
        /// </remarks>
        public Task<ControlCommandResult> RunCommandAsync(
            string queryId,
            ControlCommand command,
            CancellationToken cancellationToken) =>
            _commandHost?.RunCommandAsync(queryId, command, cancellationToken)
            ?? Task.FromResult(ControlCommandResult.Failed("界面没有注册命令执行者（该查询窗口可能已关闭）。"));
    }
}
