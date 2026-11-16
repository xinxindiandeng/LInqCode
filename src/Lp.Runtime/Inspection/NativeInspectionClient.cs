using System.Diagnostics;
using System.Text.Json;
using Lp.Abstractions.Inspection;

namespace Lp.Runtime.Inspection;

/// <summary>通过独立 Lp.Host 进程做原生反汇编，避免 UI 进程被 JIT 探测影响。</summary>
public sealed class NativeInspectionClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string? _hostPath;
    private readonly TimeSpan _timeout;

    public NativeInspectionClient(string? hostPath = null, TimeSpan? timeout = null)
    {
        _hostPath = hostPath;
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
    }

    public async Task<NativeInspectionResult> InspectAsync(
        string assemblyPath,
        IReadOnlyList<int> metadataTokens,
        CancellationToken cancellationToken)
    {
        var hostPath = _hostPath ?? Path.Combine(AppContext.BaseDirectory, "Lp.Host.exe");
        if (!File.Exists(hostPath))
        {
            return new NativeInspectionResult([], [$"找不到检查宿主：{hostPath}"]);
        }

        if (metadataTokens.Count == 0)
        {
            return new NativeInspectionResult([]);
        }

        var startInfo = new ProcessStartInfo(hostPath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("--inspect");
        startInfo.Environment["DOTNET_TieredCompilation"] = "0";
        startInfo.Environment["DOTNET_TieredPGO"] = "0";

        using var process = new Process { StartInfo = startInfo };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        try
        {
            process.Start();
            var request = new NativeInspectionRequest(assemblyPath, metadataTokens);
            await JsonSerializer
                .SerializeAsync(process.StandardInput.BaseStream, request, JsonOptions, timeout.Token)
                .ConfigureAwait(false);
            process.StandardInput.Close();

            // 两路输出必须同时排空；先顺序读完 stdout 可能被写满 stderr 的子进程卡死。
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (process.ExitCode != 0)
            {
                return new NativeInspectionResult([], [$"检查宿主退出码 {process.ExitCode}：{stderr.Trim()}"]);
            }

            var result = JsonSerializer.Deserialize<NativeInspectionResult>(stdout, JsonOptions);
            return result ?? new NativeInspectionResult([], ["检查宿主返回空结果。"]);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return new NativeInspectionResult([], ["原生反汇编超时。"]);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
        {
            TryKill(process);
            return new NativeInspectionResult([], [$"原生反汇编失败：{ex.Message}"]);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // 进程已退出
        }
    }
}
