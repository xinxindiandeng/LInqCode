using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Protocol;
using LinqCode.Protocol.Plugins;
using LinqCode.Protocol.Rpc;
using Microsoft.Extensions.Logging;
using StreamJsonRpc;

namespace LinqCode.PluginHost.Loading;

internal sealed partial class ProcessPluginSession : IAsyncDisposable
{
    // 观测上报：吞掉任务异常的观察器与错误上报入口。
    private static void Observe(Task task) =>
        _ = task.ContinueWith(
            completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private void Report(
        Exception exception,
        string operation,
        IReadOnlyDictionary<string, string>? attributes = null)
    {
        _reporter?.Report(exception, new ErrorContext
        {
            Source = ErrorSource.Process,
            PluginId = _pluginId,
            ComponentId = "ProcessPlugin",
            Operation = operation,
            Attributes = attributes,
        });
    }
}
