using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Extensibility;
using LinqCode.PluginHost.Discovery;
using LinqCode.PluginHost.Loading;
using LinqCode.PluginHost.Modules;
using LinqCode.PluginHost.Permissions;
using Microsoft.Extensions.Logging;

namespace LinqCode.PluginHost;

public sealed partial class PluginHost
{
    public async Task ExecuteCommandAsync(
        string commandId,
        PluginCommandInvocation invocation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        var owner = FindCommandOwner(commandId);
        if (owner is not null)
        {
            switch (owner.State)
            {
                case PluginState.Disabled:
                    throw new InvalidOperationException($"插件已禁用：{owner.Manifest.Id}");
                case PluginState.Unloaded:
                    throw new InvalidOperationException($"插件已卸载：{owner.Manifest.Id}");
                case PluginState.Faulted:
                    throw new PluginLoadException(
                        owner.ErrorCode ?? PluginErrorCodes.InitializeFailed,
                        owner.ErrorMessage ?? $"插件不可用：{owner.Manifest.Id}");
            }

            if (owner.State != PluginState.Active)
            {
                var activation = await EnsureActiveAsync(owner, cancellationToken).ConfigureAwait(false);
                if (!activation.Success)
                {
                    RaiseChanged();
                    throw new PluginLoadException(
                        activation.ErrorCode ?? PluginErrorCodes.InitializeFailed,
                        activation.ErrorMessage ?? $"插件激活失败：{owner.Manifest.Id}");
                }

                // 激活后运行时命令才存在，贡献表要跟着刷新一次。
                RaiseChanged();
            }
        }

        if (!_registry.TryGetCommand(commandId, out var pluginId, out var command))
        {
            if (owner is not null)
            {
                throw new PluginLoadException(
                    PluginErrorCodes.DescriptorMismatch,
                    $"插件命令与清单贡献不一致：{commandId}");
            }

            throw new InvalidOperationException($"插件命令不存在：{commandId}");
        }

        var handle = owner ?? GetHandle(pluginId);
        if (owner is not null && !string.Equals(owner.Manifest.Id, pluginId, StringComparison.Ordinal))
        {
            throw new PluginLoadException(
                PluginErrorCodes.DescriptorMismatch,
                $"命令 {commandId} 归属插件与清单不一致");
        }

        if (handle.State != PluginState.Active)
        {
            throw new InvalidOperationException($"插件未处于活动状态：{handle.Manifest.Id}");
        }

        var context = new PluginCommandContext(
            invocation.CurrentFilePath,
            invocation.CurrentScriptText,
            invocation.ReplaceScriptTextAsync);

        try
        {
            await command.Execute(context, cancellationToken).ConfigureAwait(false);
            _health.Reset(pluginId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var reportId = _reporter?.Report(ex, new ErrorContext
            {
                Source = ErrorSource.Plugin,
                PluginId = pluginId,
                ComponentId = "Command",
                Operation = commandId,
            });
            if (!string.IsNullOrEmpty(reportId) && !string.Equals(reportId, "--------", StringComparison.Ordinal))
            {
                ex.Data["ReportId"] = reportId;
            }

            _logger?.LogWarning(ex, "插件命令执行失败：{PluginId} {CommandId}", pluginId, commandId);
            if (_health.RecordFailure(pluginId, PluginErrorCodes.InitializeFailed))
            {
                handle.ErrorCode = PluginErrorCodes.DisabledByFailures;
                handle.ErrorMessage = "插件连续失败，已自动禁用";
                await DisableAsync(pluginId, CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
    }

    private PluginHandle? FindCommandOwner(string commandId)
    {
        lock (_gate)
        {
            return _handles.Values.FirstOrDefault(handle => handle.Manifest.DeclaresCommand(commandId));
        }
    }
}
