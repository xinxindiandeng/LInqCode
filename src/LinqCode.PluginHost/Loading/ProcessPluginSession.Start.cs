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
    // 启动：建管道 → 起进程 → 握手校验（插件 id、API 版本）→ 白名单校验。任一环节失败都要能说清原因。
    public async Task<PluginHelloResponse> StartAsync(
        string executablePath,
        string expectedPluginId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(executablePath);
        ArgumentException.ThrowIfNullOrEmpty(expectedPluginId);
        if (!IsAllowed(executablePath))
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessStart,
                $"进程插件可执行文件不在白名单：{executablePath}");
        }

        if (!File.Exists(executablePath))
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessStart,
                $"找不到进程插件可执行文件：{executablePath}");
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        // 名字必须短：Unix 上它会落成 $TMPDIR/CoreFxPipe_<name> 的 socket 文件，
        // 而 sun_path 只容 104 字节。macOS 的 TMPDIR（/var/folders/xx/xxxxxxxx/T/）比
        // Linux 的 /tmp 长约 40 字符，原本 32 字符的 GUID 正好把总长顶到 105 —— Linux 绿、
        // macOS 全红。8 字节随机（16 hex）对「同机并发的几个插件会话」已经够用。
        var pipeName = ProtocolConstants.PipePrefix + "plugin-"
            + Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        _server = PluginRpcConnection.CreateServerStream(pipeName);

        try
        {
            _process = StartProcess(executablePath, pipeName, token);
            _pluginId = expectedPluginId;
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            handshake.CancelAfter(_options.HandshakeTimeout);

            await _server.WaitForConnectionAsync(handshake.Token).ConfigureAwait(false);

            _rpc = RpcConnection.CreateRpc(_server);
            _proxy = _rpc.Attach<IPluginRpc>();
            _rpc.StartListening();

            var hello = await _proxy
                .HelloAsync(
                    new PluginHelloRequest(token, _hostVersion, PluginRpcConstants.CurrentApiVersion),
                    handshake.Token)
                .ConfigureAwait(false);

            ValidateHello(hello, expectedPluginId);
            _pluginId = hello.PluginId;
            _logger?.LogInformation(
                "进程插件已连接：{PluginId} Pid={Pid}",
                _pluginId,
                _process.Id);
            return hello;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            var exception = new PluginLoadException(
                PluginErrorCodes.ProcessHandshake,
                $"进程插件握手超时：{expectedPluginId}");
            Report(exception, "Handshake");
            await DisposeAsync().ConfigureAwait(false);
            throw exception;
        }
        catch (OperationCanceledException)
        {
            await DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var failure = exception as PluginLoadException ??
                          new PluginLoadException(
                              PluginErrorCodes.ProcessHandshake,
                              $"进程插件握手失败：{exception.Message}",
                              exception);
            Report(failure, "Handshake");
            await DisposeAsync().ConfigureAwait(false);
            throw failure;
        }
    }

    private Process StartProcess(string executablePath, string pipeName, string token)
    {
        var info = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executablePath) ?? AppContext.BaseDirectory,
        };
        info.ArgumentList.Add(PluginRpcConstants.PipeArgument);
        info.ArgumentList.Add(pipeName);
        info.ArgumentList.Add(PluginRpcConstants.TokenArgument);
        info.ArgumentList.Add(token);

        Process process;
        try
        {
            process = Process.Start(info) ??
                      throw new PluginLoadException(
                          PluginErrorCodes.ProcessStart,
                          $"进程插件启动失败：{executablePath}");
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessStart,
                $"进程插件启动失败：{exception.Message}",
                exception);
        }

        _stderr = process.StandardError.ReadToEndAsync();
        _stdout = process.StandardOutput.ReadToEndAsync();
        return process;
    }

    private void ValidateHello(PluginHelloResponse hello, string expectedPluginId)
    {
        if (!string.Equals(hello.PluginId, expectedPluginId, StringComparison.Ordinal))
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessProtocol,
                $"进程插件身份不匹配：期望 {expectedPluginId}，实际 {hello.PluginId}");
        }

        if (!IsCompatibleApiVersion(hello.ApiVersion))
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessProtocol,
                $"进程插件 RPC 版本不兼容：{hello.ApiVersion}");
        }
    }

    private static bool IsCompatibleApiVersion(string apiVersion) =>
        Version.TryParse(apiVersion, out var actual) &&
        Version.TryParse(PluginRpcConstants.CurrentApiVersion, out var expected) &&
        actual.Major == expected.Major;

    private bool IsAllowed(string executablePath)
    {
        if (_options.AllowedExecutables.Count == 0)
        {
            return false;
        }

        var fullPath = Path.GetFullPath(executablePath);
        var fileName = Path.GetFileName(fullPath);
        return _options.AllowedExecutables.Any(entry =>
            string.Equals(Path.GetFullPath(entry), fullPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(entry), fileName, StringComparison.OrdinalIgnoreCase));
    }
}
