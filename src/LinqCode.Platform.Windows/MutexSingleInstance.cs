using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using LinqCode.Platform.Abstractions;

namespace LinqCode.Platform.Windows;

/// <summary>
/// 会话级单实例：互斥量放在 <c>Local\</c>，不同登录会话/远程桌面互不影响。
/// 后来者通过命名管道把启动参数交给主实例，由主实例打开文件。
/// </summary>
public sealed class MutexSingleInstance : ISingleInstance
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listener;
    private bool _disposed;

    public MutexSingleInstance(string name = @"Local\LinqCode.SingleInstance")
    {
        _pipeName = $"LinqCode.SingleInstance.{Process.GetCurrentProcess().SessionId}";
        _mutex = new Mutex(initiallyOwned: true, name, out bool createdNew);
        IsPrimary = createdNew;
        if (IsPrimary)
        {
            _listener = Task.Run(ListenAsync);
        }
    }

    public event EventHandler<SingleInstanceActivationEventArgs>? Activated;

    public bool IsPrimary { get; private set; }

    public bool TryAcquire() => IsPrimary;

    public bool TryNotifyPrimary(IReadOnlyList<string> arguments)
    {
        if (IsPrimary || _disposed)
        {
            return false;
        }

        var payload = JsonSerializer.Serialize(arguments);
        // 最多约 1s：主线程启动路径同步等待，不能让「通知主实例」拖慢冷启动。
        // 连接超时 150ms + 递增退避（25/50/100/100ms），兼顾主实例尚在启动的容错。
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (_disposed)
            {
                return false;
            }

            try
            {
                using var client = new NamedPipeClientStream(
                    ".",
                    _pipeName,
                    PipeDirection.Out,
                    PipeOptions.Asynchronous);
                client.Connect(150);
                using var writer = new StreamWriter(client, new UTF8Encoding(false));
                writer.WriteLine(payload);
                writer.Flush();
                return true;
            }
            catch (TimeoutException)
            {
                // 主实例还在启动、管道尚未就绪，稍后重试。
                Thread.Sleep(Math.Min(25 << attempt, 100));
            }
            catch (IOException)
            {
                Thread.Sleep(Math.Min(25 << attempt, 100));
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();
        try
        {
            _listener?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        catch (ObjectDisposedException)
        {
            // 监听任务内部可能恰好在取消后触碰了已释放的资源
        }

        // 必须等监听任务真正退出再释放 CTS：ListenAsync 若仍停在 WaitForConnectionAsync/
        // ReadLineAsync 上，提前 Dispose 会让它抛 ObjectDisposedException（不在 catch 白名单），
        // 成为未观察任务异常并被 CrashGuard 上报为假阳性。超时未退出时宁可留下 CTS 不释放
        // （进程即将退出，资源由进程回收），也不制造假阳性。
        if (_listener is null || _listener.IsCompleted)
        {
            _cts.Dispose();
        }

        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 非主实例未持有互斥量，释放失败可忽略
        }

        _mutex.Dispose();
    }

    private async Task ListenAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var arguments = JsonSerializer.Deserialize<string[]>(line) ?? [];
                Activated?.Invoke(this, new SingleInstanceActivationEventArgs(arguments));
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                // 客户端提前断开或管道被替换，继续等待下一次连接。
            }
            catch (ObjectDisposedException)
            {
                // Dispose 超时后与监听循环的竞态：直接退出，不再重建管道。
                break;
            }
            catch (UnauthorizedAccessException)
            {
                break;
            }
        }
    }
}
