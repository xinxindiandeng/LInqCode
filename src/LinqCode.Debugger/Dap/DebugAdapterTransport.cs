using System.Diagnostics;
using System.Text;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

/// <summary>与调试适配器之间的字节通道；测试可替换为内存实现。</summary>
public interface IDebugAdapterTransport : IAsyncDisposable
{
    Stream Input { get; }

    Stream Output { get; }

    bool HasExited { get; }

    string StandardError { get; }

    void Kill();

    Task WaitForExitAsync(CancellationToken cancellationToken);
}

internal sealed class ProcessDebugAdapterTransport : IDebugAdapterTransport
{
    private const int ErrorTailLimit = 8192;
    private readonly Process _process;
    private readonly StringBuilder _standardError = new();
    private readonly Task _errorPump;

    private ProcessDebugAdapterTransport(Process process)
    {
        _process = process;
        Input = process.StandardOutput.BaseStream;
        Output = process.StandardInput.BaseStream;
        _errorPump = PumpErrorAsync();
    }

    public Stream Input { get; }

    public Stream Output { get; }

    public bool HasExited
    {
        get
        {
            try
            {
                return _process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }

    public string StandardError
    {
        get
        {
            lock (_standardError)
            {
                return _standardError.ToString();
            }
        }
    }

    public static ProcessDebugAdapterTransport Start(
        string adapterPath,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo = new ProcessStartInfo(adapterPath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
        };
        startInfo.ArgumentList.Add("--interpreter=vscode");

        // 排障开关：只在显式设置时加 --log，正常路径不产生额外磁盘写入。
        var logPath = Environment.GetEnvironmentVariable(NetCoreDbgLocator.LogEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(logPath))
        {
            startInfo.ArgumentList.Add($"--log={logPath}");
        }

        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                startInfo.Environment[key] = value;
            }
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new DebugSessionException("无法启动 netcoredbg 调试适配器。") { Code = DebugErrorCodes.AdapterStartFailed };
        }
        catch (Exception ex) when (ex is not DebugSessionException)
        {
            throw new DebugSessionException($"无法启动 netcoredbg 调试适配器：{ex.Message}", ex)
            {
                Code = DebugErrorCodes.AdapterStartFailed,
            };
        }

        return new ProcessDebugAdapterTransport(process);
    }

    public void Kill()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    public async Task WaitForExitAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        Kill();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        try
        {
            await _errorPump.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 进程被杀时错误泵可能以任意异常结束；这里只负责观察，避免未观察的 TaskException。
        }

        _process.Dispose();
    }

    private async Task PumpErrorAsync()
    {
        try
        {
            while (await _process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lock (_standardError)
                {
                    _standardError.AppendLine(line);
                    if (_standardError.Length > ErrorTailLimit)
                    {
                        _standardError.Remove(0, _standardError.Length - ErrorTailLimit);
                    }
                }
            }
        }
        catch (Exception)
        {
            // 适配器退出/进程被杀会让 stderr 读取以各种异常结束；错误泵是best-effort，观察即可。
        }
    }
}
