using System.Windows;
using LinqCode.PluginHost;

namespace LinqCode.App;

/// <summary>插件剪贴板权限的 WPF 后端；PluginHost 本身不引用 WPF。</summary>
internal sealed class WpfPluginClipboard : IPluginClipboardBackend
{
    public string? GetText() => Clipboard.ContainsText() ? Clipboard.GetText() : null;

    public void SetText(string text) => Clipboard.SetText(text);
}
