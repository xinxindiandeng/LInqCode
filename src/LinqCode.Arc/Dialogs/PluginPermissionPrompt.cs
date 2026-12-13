using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using LinqCode.Abstractions.Plugins;
using LinqCode.Arc.Localization;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>把插件宿主的权限征询转成 Arc 的确认框；征询可能来自后台线程。</summary>
/// <remarks>
/// 宿主的权限征询发生在插件加载或命令触发时，弹窗只能在界面线程做，所以这里统一切回
/// <see cref="Dispatcher.UIThread"/>。没有主窗口可挂（离屏验收）时一律按拒绝处理，
/// 与宿主「没有征询入口就拒绝需确认的权限」的默认策略保持一致。
/// </remarks>
public sealed class PluginPermissionPrompt : IPluginPermissionPrompt
{
    public async Task<PluginPermissionDecision> RequestAsync(
        PluginPermissionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (Dispatcher.UIThread.CheckAccess())
        {
            return await ShowAsync(request, cancellationToken).ConfigureAwait(true);
        }

        return await Dispatcher.UIThread
            .InvokeAsync(() => ShowAsync(request, cancellationToken))
            .ConfigureAwait(true);
    }

    private static async Task<PluginPermissionDecision> ShowAsync(
        PluginPermissionRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (owner is null)
        {
            return PluginPermissionDecision.Denied;
        }

        var localizer = ArcLocalizationHub.Current;
        var intro = localizer?.Format("Dialog.Plugins.PermissionIntro", request.PluginName, request.PluginId)
            ?? $"{request.PluginName}（{request.PluginId}）请求以下权限：";
        var lines = DescribePermissions(request.Permissions, localizer);

        var dialog = new ConfirmDialog(
            localizer?["Dialog.Plugins.PermissionTitle"] ?? "插件权限请求",
            intro + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, lines),
            localizer?["Dialog.Plugins.Allow"] ?? "允许");

        return await dialog.ShowDialog<bool>(owner).ConfigureAwait(true)
            ? PluginPermissionDecision.Allowed
            : PluginPermissionDecision.Denied;
    }

    private static IEnumerable<string> DescribePermissions(PluginPermissions permissions, ILocalizer? localizer)
    {
        foreach (var permission in Enum.GetValues<PluginPermissions>())
        {
            if (permission == PluginPermissions.None || !permissions.HasFlag(permission))
            {
                continue;
            }

            yield return "• " + (localizer?["Dialog.Plugins.Permission." + permission] ?? permission.ToString());
        }
    }
}
