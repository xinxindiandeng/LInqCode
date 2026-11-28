using LinqCode.Abstractions.Modules;

namespace LinqCode.PluginHost.Modules;

/// <summary>
/// 把插件的激活/挂起映射成内核的 <see cref="IModule"/>。
/// 这里**不**注册贡献：插件贡献由 <c>PluginHost.SyncContributions</c> 写进同一张贡献表，
/// 两边都写会互相覆盖。
/// </summary>
internal sealed class PluginModuleAdapter : IModule
{
    private readonly IPluginActivationSurface _host;

    public PluginModuleAdapter(ModuleDescriptor descriptor, IPluginActivationSurface host)
    {
        Descriptor = descriptor;
        _host = host;
    }

    public ModuleDescriptor Descriptor { get; }

    public async ValueTask InitializeAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = await _host
            .ActivateForModuleAsync(Descriptor.Id, Descriptor.SourcePath, cancellationToken)
            .ConfigureAwait(false);
        if (result.Success)
        {
            return;
        }

        var message = $"{Descriptor.Id} 激活失败：{result.ErrorCode} {result.ErrorMessage}".TrimEnd();
        var exception = new ModuleException(ModuleErrorCodes.ActivationFailed, message);
        if (!string.IsNullOrEmpty(result.ErrorCode))
        {
            // 内核只认 MOD 段位；插件侧的 PLG 码放进 Data，诊断面板能追到具体原因。
            exception.Data["PluginErrorCode"] = result.ErrorCode;
        }

        if (!string.IsNullOrEmpty(result.ReportId))
        {
            exception.Data["ReportId"] = result.ReportId;
        }

        throw exception;
    }

    /// <summary>内核卸载 → 插件退回 Registered；用户级卸载仍走 IPluginManager.UnloadAsync。</summary>
    public ValueTask ShutdownAsync(CancellationToken cancellationToken) =>
        new(_host.SuspendForModuleAsync(Descriptor.Id, cancellationToken));
}
