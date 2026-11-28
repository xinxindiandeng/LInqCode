using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Extensibility;
using LinqCode.PluginHost.Permissions;
using Microsoft.Extensions.Logging;

namespace LinqCode.PluginHost.Loading;

/// <summary>插件加载器：ALC 加载、元数据校验、权限征询与初始化超时控制。</summary>
internal sealed class PluginLoader
{
    private readonly PluginHostOptions _options;
    private readonly PluginRegistry _registry;
    private readonly PluginPermissionBroker _permissions;
    private readonly ILogger? _logger;
    private readonly IErrorReporter? _reporter;

    public PluginLoader(
        PluginHostOptions options,
        PluginRegistry registry,
        PluginPermissionBroker permissions,
        ILogger? logger)
    {
        _options = options;
        _registry = registry;
        _permissions = permissions;
        _logger = logger;
        _reporter = options.Reporter;
    }

    public async Task<PluginLoadResult> LoadAsync(PluginHandle handle, CancellationToken cancellationToken)
    {
        var manifest = handle.Manifest;
        handle.State = PluginState.Loaded;
        handle.ErrorCode = null;
        handle.ErrorMessage = null;

        try
        {
            var entryPath = manifest.ResolveEntryPath(handle.Directory);
            var loadContext = new PluginLoadContext(manifest.Id, entryPath);
            handle.LoadContext = loadContext;

            var plugin = CreatePlugin(loadContext, entryPath, manifest);
            handle.Plugin = plugin;

            ValidateMetadata(manifest, plugin.Metadata);

            var granted = await _permissions.RequestAsync(manifest, cancellationToken).ConfigureAwait(false);
            if ((manifest.Permissions & ~granted) != PluginPermissions.None)
            {
                throw new PluginLoadException(
                    PluginErrorCodes.Permission,
                    $"插件 {manifest.Name} 的权限请求被拒绝");
            }

            var context = CreateContext(manifest, granted);
            handle.Context = context;
            handle.GrantedPermissions = granted;

            await InitializeAsync(plugin, context, manifest).ConfigureAwait(false);
            ValidateContributions(manifest);

            handle.State = PluginState.Active;
            handle.Probe = new WeakReference(plugin);
            _logger?.LogInformation("插件已激活：{PluginId} {Version}", manifest.Id, manifest.Version);
            return new PluginLoadResult(manifest.Id, true, PluginState.Active, null, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Cleanup(handle);
            handle.State = PluginState.Faulted;
            handle.ErrorCode = PluginErrorCodes.InitializeTimeout;
            handle.ErrorMessage = "插件加载已取消";
            throw;
        }
        catch (Exception ex)
        {
            var failure = ex as PluginLoadException ??
                          new PluginLoadException(PluginErrorCodes.InitializeFailed, ex.Message, ex);
            var reportId = _reporter?.Report(ex, new ErrorContext
            {
                Source = ErrorSource.Plugin,
                PluginId = manifest.Id,
                ComponentId = "Load",
                Operation = "Load",
            });
            Cleanup(handle);
            handle.State = PluginState.Faulted;
            handle.ErrorCode = failure.Code;
            handle.ErrorMessage = failure.Message;
            _logger?.LogWarning(ex, "插件加载失败：{PluginId} {Code}", manifest.Id, failure.Code);
            return new PluginLoadResult(manifest.Id, false, PluginState.Faulted, failure.Code, failure.Message)
            {
                ReportId = IsReportId(reportId) ? reportId : null,
            };
        }
    }

    private static bool IsReportId(string? reportId) =>
        !string.IsNullOrEmpty(reportId) && !string.Equals(reportId, "--------", StringComparison.Ordinal);

    private static IPlugin CreatePlugin(PluginLoadContext loadContext, string entryPath, PluginManifest manifest)
    {
        System.Reflection.Assembly assembly;
        try
        {
            assembly = loadContext.LoadFromAssemblyPath(entryPath);
        }
        catch (System.IO.FileNotFoundException ex)
        {
            throw new PluginLoadException(
                PluginErrorCodes.Dependency,
                $"插件依赖缺失：{ex.FileName ?? entryPath}",
                ex);
        }
        catch (Exception ex) when (ex is BadImageFormatException or FileLoadException)
        {
            throw new PluginLoadException(PluginErrorCodes.EntryType, $"无法加载入口程序集：{manifest.EntryAssembly}", ex);
        }

        var type = assembly.GetType(manifest.EntryType, throwOnError: false);
        if (type is null ||
            type.IsAbstract ||
            !typeof(IPlugin).IsAssignableFrom(type) ||
            type.GetConstructor(Type.EmptyTypes) is null)
        {
            throw new PluginLoadException(
                PluginErrorCodes.EntryType,
                $"入口类型不存在或未实现 IPlugin：{manifest.EntryType}");
        }

        try
        {
            return (IPlugin)Activator.CreateInstance(type)!;
        }
        catch (Exception ex)
        {
            throw new PluginLoadException(
                PluginErrorCodes.InitializeFailed,
                $"插件入口构造失败：{manifest.EntryType}",
                ex);
        }
    }

    private static void ValidateMetadata(PluginManifest manifest, PluginMetadata metadata)
    {
        if (!string.Equals(manifest.Id, metadata.Id, StringComparison.Ordinal) ||
            !string.Equals(manifest.Version, metadata.Version, StringComparison.Ordinal) ||
            !string.Equals(manifest.ApiVersion, metadata.ApiVersion, StringComparison.Ordinal) ||
            manifest.Capabilities != metadata.Capabilities)
        {
            throw new PluginLoadException(
                PluginErrorCodes.Capability,
                $"插件元数据与 plugin.json 不一致：{manifest.Id}");
        }
    }

    private PluginContext CreateContext(PluginManifest manifest, PluginPermissions granted)
    {
        var dataFolder = Path.Combine(_options.DataRoot, manifest.Id);
        var tempFolder = Path.Combine(_options.DataRoot, ".temp", manifest.Id);
        Directory.CreateDirectory(dataFolder);
        Directory.CreateDirectory(tempFolder);

        return new PluginContext(
            manifest,
            dataFolder,
            tempFolder,
            granted,
            _registry,
            _options.Clipboard,
            _options.ProcessWhitelist,
            _logger)
        {
            HostVersion = _options.HostVersion,
        };
    }

    private async Task InitializeAsync(IPlugin plugin, PluginContext context, PluginManifest manifest)
    {
        context.OpenRegistration();
        using var timeout = new CancellationTokenSource(_options.InitializeTimeout);
        try
        {
            await plugin
                .InitializeAsync(context, timeout.Token)
                .AsTask()
                .WaitAsync(timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new PluginLoadException(
                PluginErrorCodes.InitializeTimeout,
                $"插件初始化超时（{_options.InitializeTimeout.TotalSeconds:0} 秒）：{manifest.Name}");
        }
        catch (PluginCapabilityException ex)
        {
            throw new PluginLoadException(ex.Code, ex.Message, ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new PluginLoadException(
                PluginErrorCodes.InitializeFailed,
                $"插件初始化异常：{ex.Message}",
                ex);
        }
        finally
        {
            context.CloseRegistration();
        }
    }

    private void ValidateContributions(PluginManifest manifest)
    {
        var declared = manifest.CommandContributions;
        if (declared.Count == 0)
        {
            return;
        }

        var expected = declared.Select(contribution => contribution.Id).OrderBy(id => id, StringComparer.Ordinal);
        var registered = _registry.GetCommandIds(manifest.Id);
        if (!expected.SequenceEqual(registered, StringComparer.Ordinal))
        {
            throw new PluginLoadException(
                PluginErrorCodes.DescriptorMismatch,
                $"插件命令与清单贡献不一致：{manifest.Id}");
        }
    }

    private void Cleanup(PluginHandle handle)
    {
        try
        {
            handle.Context?.Close();
        }
        catch (ObjectDisposedException)
        {
        }

        _registry.RemovePlugin(handle.Manifest.Id);

        var loadContext = handle.LoadContext;
        handle.ClearReferences();
        try
        {
            loadContext?.Unload();
        }
        catch (InvalidOperationException)
        {
        }
    }
}
