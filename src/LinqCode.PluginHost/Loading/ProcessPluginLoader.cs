using System.Collections.Concurrent;
using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Extensibility;
using LinqCode.PluginHost.Permissions;
using LinqCode.Protocol.Plugins;
using Microsoft.Extensions.Logging;

namespace LinqCode.PluginHost.Loading;

/// <summary>
/// 进程插件加载器：清单声明的命令被代理到独立进程的命名管道。
/// 崩溃与超时只影响该插件，宿主进程不受影响；驱动/渲染器仍需进程内插件。
/// </summary>
internal sealed class ProcessPluginLoader
{
    /// <summary>会话自己会上报的错误码；加载器不重复上报，否则同一故障会有两条报告。</summary>
    private static readonly HashSet<string> SessionReportedCodes = new(StringComparer.Ordinal)
    {
        PluginErrorCodes.ProcessStart,
        PluginErrorCodes.ProcessHandshake,
        PluginErrorCodes.ProcessTimeout,
        PluginErrorCodes.ProcessCrashed,
        PluginErrorCodes.ProcessProtocol,
    };

    private readonly PluginHostOptions _options;
    private readonly PluginRegistry _registry;
    private readonly PluginPermissionBroker _permissions;
    private readonly ILogger? _logger;
    private readonly IErrorReporter? _reporter;
    private readonly ConcurrentDictionary<string, ProcessPluginSession> _sessions =
        new(StringComparer.Ordinal);

    public ProcessPluginLoader(
        PluginHostOptions options,
        PluginRegistry registry,
        PluginPermissionBroker permissions,
        ILogger? logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _permissions = permissions ?? throw new ArgumentNullException(nameof(permissions));
        _logger = logger;
        _reporter = options.Reporter;
    }

    public bool HasSession(string pluginId) => _sessions.ContainsKey(pluginId);

    public async Task<PluginLoadResult> LoadAsync(PluginHandle handle, CancellationToken cancellationToken)
    {
        var manifest = handle.Manifest;
        handle.State = PluginState.Loaded;
        handle.ErrorCode = null;
        handle.ErrorMessage = null;

        try
        {
            var executable = manifest.ResolveExecutablePath(handle.Directory);
            var granted = await _permissions.RequestAsync(manifest, cancellationToken).ConfigureAwait(false);
            if ((manifest.Permissions & ~granted) != PluginPermissions.None)
            {
                throw new PluginLoadException(
                    PluginErrorCodes.Permission,
                    $"插件 {manifest.Name} 的权限请求被拒绝");
            }

            if ((granted & PluginPermissions.Process) != PluginPermissions.Process)
            {
                throw new PluginLoadException(
                    PluginErrorCodes.Permission,
                    $"进程插件未获得 process 权限：{manifest.Id}");
            }

            handle.GrantedPermissions = granted;

            var session = new ProcessPluginSession(
                CreateOptions(executable),
                _reporter,
                _logger,
                _options.HostVersion.ToString());
            var hello = await session
                .StartAsync(executable, manifest.Id, cancellationToken)
                .ConfigureAwait(false);

            // 清单是菜单的唯一依据，握手返回的命令集必须与它一致，否则菜单会指向不存在的命令。
            ValidateCommands(manifest, hello.Commands);
            RegisterCommands(manifest, session);

            _sessions[manifest.Id] = session;
            handle.ProcessSession = session;
            handle.State = PluginState.Active;
            _logger?.LogInformation(
                "进程插件已激活：{PluginId} {Version} 命令 {Count} 个",
                manifest.Id,
                hello.PluginVersion,
                hello.Commands.Count);
            return new PluginLoadResult(manifest.Id, true, PluginState.Active, null, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await CleanupAsync(manifest.Id).ConfigureAwait(false);
            handle.State = PluginState.Faulted;
            handle.ErrorCode = PluginErrorCodes.InitializeTimeout;
            handle.ErrorMessage = "进程插件加载已取消";
            throw;
        }
        catch (Exception exception)
        {
            var failure = exception as PluginLoadException ??
                          new PluginLoadException(PluginErrorCodes.InitializeFailed, exception.Message, exception);
            var reportId = SessionReportedCodes.Contains(failure.Code)
                ? null
                : _reporter?.Report(exception, new ErrorContext
                {
                    Source = ErrorSource.Plugin,
                    PluginId = manifest.Id,
                    ComponentId = "ProcessLoad",
                    Operation = "Load",
                });

            await CleanupAsync(manifest.Id).ConfigureAwait(false);
            handle.State = PluginState.Faulted;
            handle.ErrorCode = failure.Code;
            handle.ErrorMessage = failure.Message;
            _logger?.LogWarning(exception, "进程插件加载失败：{PluginId} {Code}", manifest.Id, failure.Code);
            return new PluginLoadResult(manifest.Id, false, PluginState.Faulted, failure.Code, failure.Message)
            {
                ReportId = IsReportId(reportId) ? reportId : null,
            };
        }
    }

    public async Task DetachAsync(string pluginId)
    {
        await CleanupAsync(pluginId).ConfigureAwait(false);
        _registry.RemovePlugin(pluginId);
    }

    private async Task CleanupAsync(string pluginId)
    {
        if (!_sessions.TryRemove(pluginId, out var session))
        {
            return;
        }

        try
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.LogDebug(exception, "进程插件停止异常：{PluginId}", pluginId);
        }
    }

    /// <summary>
    /// 插件目录内的入口可执行文件由宿主自己解析，与加载程序集属于同一信任层级，
    /// 因此自动加入白名单；插件**另外**调起的进程仍必须显式配置在 ProcessWhitelist 中。
    /// </summary>
    private ProcessPluginOptions CreateOptions(string executablePath)
    {
        var allowed = new HashSet<string>(_options.ProcessWhitelist, StringComparer.OrdinalIgnoreCase)
        {
            executablePath,
        };

        return new ProcessPluginOptions
        {
            AllowedExecutables = allowed,
            HandshakeTimeout = _options.InitializeTimeout,
            CommandTimeout = _options.ProcessCommandTimeout,
            ShutdownTimeout = _options.ShutdownTimeout,
        };
    }

    private static void ValidateCommands(PluginManifest manifest, IReadOnlyList<string> served)
    {
        var declared = manifest.CommandContributions
            .Select(contribution => contribution.Id)
            .OrderBy(id => id, StringComparer.Ordinal);
        var actual = (served ?? Array.Empty<string>())
            .OrderBy(id => id, StringComparer.Ordinal);

        if (!declared.SequenceEqual(actual, StringComparer.Ordinal))
        {
            throw new PluginLoadException(
                PluginErrorCodes.DescriptorMismatch,
                $"进程插件命令与清单贡献不一致：{manifest.Id}" +
                $"（声明 [{string.Join(", ", declared)}]，实际 [{string.Join(", ", actual)}]）");
        }
    }

    private void RegisterCommands(PluginManifest manifest, ProcessPluginSession session)
    {
        var commands = manifest.CommandContributions
            .Select(contribution => new PluginCommand(
                contribution.Id,
                contribution.TextKey ?? contribution.Id,
                null,
                (context, token) => ExecuteAsync(session, contribution.Id, context, token)))
            .ToArray();

        _registry.AddCommandProvider(manifest.Id, new StaticCommandProvider(commands));
    }

    private static async Task ExecuteAsync(
        ProcessPluginSession session,
        string commandId,
        PluginCommandContext context,
        CancellationToken cancellationToken)
    {
        var response = await session
            .ExecuteCommandAsync(
                new PluginCommandRequest(commandId, context.CurrentFilePath, context.CurrentScriptText),
                cancellationToken)
            .ConfigureAwait(false);

        if (!response.Success)
        {
            throw new PluginLoadException(
                PluginErrorCodes.InitializeFailed,
                response.Message ?? $"进程插件命令执行失败：{commandId}");
        }

        if (response.ScriptText is { } script)
        {
            await context.ReplaceScriptTextAsync(script, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsReportId(string? reportId) =>
        !string.IsNullOrEmpty(reportId) && !string.Equals(reportId, "--------", StringComparison.Ordinal);

    private sealed class StaticCommandProvider : ICommandProvider
    {
        private readonly IReadOnlyList<PluginCommand> _commands;

        public StaticCommandProvider(IReadOnlyList<PluginCommand> commands) => _commands = commands;

        public IEnumerable<PluginCommand> GetCommands() => _commands;
    }
}
