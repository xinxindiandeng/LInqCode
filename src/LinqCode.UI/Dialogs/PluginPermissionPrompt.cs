using System.Windows;
using LinqCode.Abstractions.Plugins;

namespace LinqCode.UI.Dialogs;

/// <summary>把宿主权限征询转成 WPF 对话框；调用可能来自后台线程。</summary>
public sealed class PluginPermissionPrompt : IPluginPermissionPrompt
{
    public Task<PluginPermissionDecision> RequestAsync(
        PluginPermissionRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            return Task.FromResult(Show(request));
        }

        return dispatcher.InvokeAsync(
                () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return Show(request);
                },
                System.Windows.Threading.DispatcherPriority.Normal,
                cancellationToken)
            .Task;
    }

    private static PluginPermissionDecision Show(PluginPermissionRequest request)
    {
        var dialog = new PluginPermissionDialog(request)
        {
            Owner = Application.Current?.MainWindow,
        };

        dialog.ShowDialog();
        return dialog.Decision;
    }
}
