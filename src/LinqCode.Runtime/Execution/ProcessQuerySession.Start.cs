using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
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
    // 启动：握手 → 建管道 → 起宿主进程 → 绑定 RPC。三件事顺序固定，失败要回滚管道与进程，所以同片。
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_rpc is not null && _process is { HasExited: false })
        {
            return;
        }

        await _startGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_rpc is not null && _process is { HasExited: false })
            {
                return;
            }

            // rpc 还挂着但进程已退出（或调用方在半初始化状态重试）：先回收再重建。
            if (_rpc is not null || _process is not null)
            {
                _logger.LogWarning("宿主已退出，重建");
                ResetConnection();
            }

            var hostPath = _options.HostPath ?? HostExecutable.DefaultPath;
            if (!File.Exists(hostPath))
            {
                throw new FileNotFoundException("找不到查询宿主进程。", hostPath);
            }

            var pipeName = ProtocolConstants.PipePrefix + SessionId;
            // 管道名可被同用户的进程枚举，抢在 GUI 之前连上就能顶替客户端；口令在 Hello 里校验。
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            _process = StartHostProcess(hostPath, pipeName, token);

            try
            {
                await _pipe.ConnectAsync(10_000, cancellationToken).ConfigureAwait(false);

                _rpc = RpcConnection.CreateRpc(_pipe, _relay);
                _host = _rpc.Attach<IHostRpc>();
                _rpc.StartListening();

                var hello = await _host.HelloAsync(
                        new HelloRequest(
                            ProtocolConstants.CurrentVersion,
                            "0.1.0",
                            Array.Empty<string>(),
                            token),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!hello.Accepted)
                {
                    throw new InvalidOperationException($"宿主拒绝握手：{hello.Reason}");
                }

                _logger.LogInformation("宿主已连接 Session={SessionId} Pid={Pid}", SessionId, _process.Id);
            }
            catch
            {
                // 超时/握手失败也要回收子进程与管道，否则重试会落在半初始化状态。
                ResetConnection();
                throw;
            }
        }
        finally
        {
            _startGate.Release();
        }
    }

    private Process StartHostProcess(string hostPath, string pipeName, string token)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = hostPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _options.WorkingDirectory ?? AppContext.BaseDirectory,
        };
        startInfo.ArgumentList.Add("--pipe");
        startInfo.ArgumentList.Add(pipeName);
        startInfo.ArgumentList.Add("--token");
        startInfo.ArgumentList.Add(token);
        if (!string.IsNullOrWhiteSpace(_options.CompileCacheRoot))
        {
            startInfo.ArgumentList.Add("--compile-root");
            startInfo.ArgumentList.Add(_options.CompileCacheRoot);
        }

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                _logger.LogDebug("host: {Line}", e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                _logger.LogWarning("host stderr: {Line}", e.Data);
            }
        };

        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"无法启动查询宿主：{hostPath}", ex);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private void ResetConnection()
    {
        _host = null;
        _rpc?.Dispose();
        _rpc = null;
        _pipe?.Dispose();
        _pipe = null;
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // 进程已退出
        }

        _process?.Dispose();
        _process = null;
    }
}
