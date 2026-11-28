namespace LinqCode.Arc.Services.Plugins;

/// <summary>
/// 剪贴板访问的界面侧抽象。
/// </summary>
/// <remarks>
/// 插件宿主的 <c>IPluginClipboardBackend</c> 属于插件层，界面不该为了实现它去引用 <c>LinqCode.PluginHost</c>；
/// 所以服务层在这里立一个等价的小接口，由组合根把它桥接到宿主上。
/// Windows 版与 Avalonia 版各自实现这一个方法对，换平台不用动插件。
/// </remarks>
public interface IArcClipboard
{
    string? GetText();

    void SetText(string text);
}
