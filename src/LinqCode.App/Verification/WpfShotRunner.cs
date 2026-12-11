using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinqCode.App.Composition;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Diagnostics.ErrorReporting.Sinks;
using LinqCode.Diagnostics.Logging;
using LinqCode.Diagnostics.Redaction;
using LinqCode.Localization;
using LinqCode.Platform.Windows;
using LinqCode.Runtime.Settings;
using LinqCode.UI.Localization;
using LinqCode.UI.Services;
using LinqCode.UI.Themes;
using Microsoft.Extensions.Logging;

namespace LinqCode.App.Verification;

/// <summary>
/// WPF 离屏门禁：不开交互窗口，把真实结果区排版后渲染成 PNG，作为界面验收证据。
/// </summary>
/// <remarks>
/// 【为什么 WPF 也要一份】Arc 有 <c>--shot</c>，WPF 一直没有等价物 —— 结果是 WPF 的结果区
/// 换渲染管线（例如 <c>Control.Render</c> 改属性书写顺序）时，只能靠人打开界面看。
/// 审计里「WPF 离屏门禁」就是这么留成空白的。
/// <para>
/// 【与 Arc 的关键差异：没有 headless 平台】Avalonia 能起一个虚拟窗口再截图；WPF 的
/// <see cref="System.Windows.Window"/> 必须先有 HWND 才能 <c>Show</c>，而 CI 没有交互桌面。
/// 这里改走 <see cref="RenderTargetBitmap"/>：只对窗口内容做 Measure/Arrange，不建窗口句柄，
/// 因此在无桌面会话的机器上同样能出像素。
/// </para>
/// <para>
/// 【判据不是「生成了文件」】产物清单 + 末行 <c>done</c> + 退出码，三者缺一不可 ——
/// 空白 PNG 也是 PNG，只看文件存在等于没验。因此每张截图还要过两道像素级检查：
/// 抽样颜色数（不是白底）与场景截图哈希互不相同（不同结果的画面确实不同）。
/// </para>
/// </remarks>
internal static partial class WpfShotRunner
{
    private const double WindowWidth = 1360;
    private const double WindowHeight = 860;

    /// <summary>跑一整轮：建隔离组合根 → 跑查询 → 离屏渲染 → 写日志。</summary>
    public static async Task<int> RunAsync(string[] args)
    {
        var directory = ArgumentValue(args, "--out-dir")
            ?? Path.Combine(Environment.CurrentDirectory, "artifacts", "wpf-shots");
        Directory.CreateDirectory(directory);

        // 验收自己的数据根：设置、连接、编译缓存全在临时目录，跑完连目录一起删。
        var dataRoot = Path.Combine(Path.GetTempPath(), $"lp-wpf-shot-data-{Guid.NewGuid():N}");

        // WinExe 没有控制台，崩溃信息会消失；整个过程写一份阶段日志，出问题时能看到停在哪一步。
        var log = new StringBuilder();
        void Note(string message)
        {
            log.AppendLine($"{DateTime.Now:HH:mm:ss.fff} {message}");
            File.WriteAllText(Path.Combine(directory, "wpf-shot.log"), log.ToString(), new UTF8Encoding(false));
        }

        try
        {
            Note("start");
            // WebView2 的像素由浏览器进程合成，RenderTargetBitmap 截不到：不关掉它，
            // 三个场景的结果区截图都会是同一张白底。关掉后结果落进 WPF 自绘的降级文本，
            // 像素才真正来自结果内容。
            Environment.SetEnvironmentVariable("LINQCODE_SHOT_NO_WEBVIEW", "1");
            using var session = ShotSession.Create(directory, dataRoot, Note);
            await session.RunScenariosAsync().ConfigureAwait(true);
            Note("done");
            return 0;
        }
        catch (Exception ex)
        {
            log.AppendLine(ex.ToString());
            File.WriteAllText(Path.Combine(directory, "wpf-shot.log"), log.ToString(), new UTF8Encoding(false));
            return 1;
        }
        finally
        {
            TryDeleteDirectory(dataRoot);
        }
    }

    /// <summary>解析 <c>--name value</c> 形式的参数。</summary>
    private static string? ArgumentValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>删整棵验收数据目录；删不掉就留给系统临时目录回收。</summary>
    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 把元素排版到指定尺寸并画成 PNG。<paramref name="element"/> 不需要挂在已显示的窗口上。
    /// </summary>
    /// <remarks>
    /// 【为什么优先用 ActualWidth/ActualHeight】窗口的真实尺寸受屏幕工作区与 DPI 缩放限制
    /// （1360×860 的窗口在 1080p 上只排得出 1080×614）。硬按请求尺寸渲染，多出来的区域是黑的 ——
    /// 那种黑边看着像「界面没画完」，实际是截图比内容大。只有元素还没排过版时才退回请求尺寸。
    /// <para>
    /// 【为什么先 Measure 再 Arrange 再 UpdateLayout】绑定的求值、模板应用、DataGrid 的列生成
    /// 都发生在布局过程里。少任一步，截到的就是「控件都在、内容全空」的图 —— 那种图看起来
    /// 像排版问题，实际是没跑布局。
    /// </para>
    /// </remarks>
    private static void RenderTo(FrameworkElement element, string path, double fallbackWidth, double fallbackHeight)
    {
        var width = element.ActualWidth > 1 ? element.ActualWidth : fallbackWidth;
        var height = element.ActualHeight > 1 ? element.ActualHeight : fallbackHeight;

        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
