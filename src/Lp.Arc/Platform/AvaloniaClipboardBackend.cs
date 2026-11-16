using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Lp.Arc.Services.Plugins;

namespace Lp.Arc.Platform;

/// <summary>
/// 剪贴板的具体实现：用 Avalonia 的 <see cref="IClipboard"/>。
/// </summary>
/// <remarks>
/// 这一层刻意留在界面工程里：剪贴板必然依赖某个界面栈（WPF 版是 <c>WpfPluginClipboard</c>）。
/// 但界面只实现服务层的 <see cref="IArcClipboard"/>，不引用插件宿主——
/// 换平台要动的只是这一个类，插件本身一行不改。
/// <para>
/// Avalonia 12 的剪贴板换成了 data transfer 形态（<c>TryGetDataAsync</c> / <c>SetDataAsync</c>），
/// 没有现成的 <c>GetTextAsync</c>；文本要包成 <see cref="DataTransfer"/> 才能放进去。
/// </para>
/// </remarks>
internal sealed class AvaloniaClipboardBackend : IArcClipboard
{
    public string? GetText()
    {
        var clipboard = ClipboardSource();
        if (clipboard is null)
        {
            return null;
        }

        try
        {
            // 插件命令是同步调用的，这里同步等一次读；超过 500ms 就当剪贴板里没文本，不拖住 UI。
            var task = ReadTextAsync(clipboard);
            return task.Wait(TimeSpan.FromMilliseconds(500)) ? task.Result : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    public void SetText(string text)
    {
        var clipboard = ClipboardSource();
        if (clipboard is null || text is null)
        {
            return;
        }

        // ponytail: 不能在这里同步等 SetDataAsync。插件命令多在界面线程上跑，
        // 而平台剪贴板实现要把写入汇投回界面线程，同步等就是自己等自己（写不进去，界面还会卡住）。
        // 投递到界面队列后异步写：调用方只关心「放没放进去」，不需要回执。
        Dispatcher.UIThread.Post(() => _ = WriteTextAsync(clipboard, text));
    }

    private static async Task WriteTextAsync(IClipboard clipboard, string text)
    {
        try
        {
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText(text));
            await clipboard.SetDataAsync(transfer).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // 无头环境没有剪贴板实现：插件访问失败不影响主流程。
        }
    }

    private static async Task<string?> ReadTextAsync(IClipboard clipboard)
    {
        var data = await clipboard.TryGetDataAsync().ConfigureAwait(false);
        if (data is null)
        {
            return null;
        }

        try
        {
            return await data.TryGetTextAsync().ConfigureAwait(false);
        }
        finally
        {
            // 契约要求用完即释放，不要长期持有。
            (data as IDisposable)?.Dispose();
        }
    }

    private static IClipboard? ClipboardSource() =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
        ?.MainWindow?.Clipboard;
}
