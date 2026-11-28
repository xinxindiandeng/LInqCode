using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using LinqCode.Arc.Services.Plugins;

namespace LinqCode.Arc.Platform;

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
    /// <summary>上次读到的文本 + 是否建立过快照；读写都在 <see cref="_gate"/> 内。</summary>
    /// <remarks>
    /// 插件命令在界面线程上同步调用 <see cref="GetText"/>，而平台读取要跨线程汇投；
    /// 每次同步等最多 500 ms，插件密集读剪贴板时界面就一顿一顿。
    /// 改为「首次同步建快照、之后立刻返回并后台刷新」：契约不变，卡顿消失。
    /// </remarks>
    private readonly object _gate = new();

    private string? _cachedText;
    private bool _hasSnapshot;
    private bool _refreshQueued;

    public string? GetText()
    {
        var clipboard = ClipboardSource();
        if (clipboard is null)
        {
            return null;
        }

        lock (_gate)
        {
            if (_hasSnapshot)
            {
                // 有快照：立刻返回旧值，同时排队刷新给下一次调用（不阻塞调用方）。
                RequestRefresh(clipboard);
                return _cachedText;
            }
        }

        try
        {
            // 首次读没有快照可给，只能同步等一次；超过 500ms 就当剪贴板里没文本，不拖住 UI。
            var task = ReadTextAsync(clipboard);
            var text = task.Wait(TimeSpan.FromMilliseconds(500)) ? task.Result : null;
            lock (_gate)
            {
                _cachedText = text;
                _hasSnapshot = true;
            }

            return text;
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

        // 自己写进去的值就是最新快照：否则下一次 GetText 会先返回旧值再刷新，插件会看到回退。
        lock (_gate)
        {
            _cachedText = text;
            _hasSnapshot = true;
        }

        // ponytail: 不能在这里同步等 SetDataAsync。插件命令多在界面线程上跑，
        // 而平台剪贴板实现要把写入汇投回界面线程，同步等就是自己等自己（写不进去，界面还会卡住）。
        // 投递到界面队列后异步写：调用方只关心「放没放进去」，不需要回执。
        Dispatcher.UIThread.Post(() => _ = WriteTextAsync(clipboard, text));
    }

    /// <summary>排队一次后台刷新；同一时刻只排一个，避免高频 GetText 把界面队列灌满。</summary>
    private void RequestRefresh(IClipboard clipboard)
    {
        lock (_gate)
        {
            if (_refreshQueued)
            {
                return;
            }

            _refreshQueued = true;
        }

        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                var text = await ReadTextAsync(clipboard).ConfigureAwait(true);
                lock (_gate)
                {
                    _cachedText = text;
                    _hasSnapshot = true;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ObjectDisposedException)
            {
                // 剪贴板在刷新途中失效（窗口关闭）：保留旧快照即可。
            }
            finally
            {
                lock (_gate)
                {
                    _refreshQueued = false;
                }
            }
        });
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
