using LinqCode.Abstractions.Plugins;
using LinqCode.Extensibility;

namespace LinqCode.PluginHost.Loading;

/// <summary>插件剪贴板：需 clipboard 权限；后端缺失时拒绝访问。</summary>
internal sealed class PluginClipboard : IPluginClipboard
{
    private readonly PluginPermissions _granted;
    private readonly IPluginClipboardBackend? _backend;

    public PluginClipboard(PluginPermissions granted, IPluginClipboardBackend? backend)
    {
        _granted = granted;
        _backend = backend;
    }

    public string? GetText()
    {
        EnsureGranted();
        return _backend?.GetText();
    }

    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        EnsureGranted();
        _backend?.SetText(text);
    }

    private void EnsureGranted()
    {
        if ((_granted & PluginPermissions.Clipboard) != PluginPermissions.Clipboard)
        {
            throw new PluginPermissionException("clipboard", "插件未获得 clipboard 权限");
        }

        if (_backend is null)
        {
            throw new PluginPermissionException("clipboard", "宿主未提供剪贴板访问");
        }
    }
}
