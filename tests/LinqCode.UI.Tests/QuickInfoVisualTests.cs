using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Editor;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 悬停浮层的离屏渲染验收：排版、配色、文档摘要是否真的出现在画面里。
/// </summary>
/// <remarks>
/// 【为什么必须渲出来看】浮层是代码里拼的视觉树，单测只能断言"属性被赋过值"，
/// 而真正会出错的是排版：签名被截断、摘要没换行顶出边界、深色主题下正文与背景同色。
/// 这些只有拿到像素才判得出来。
/// <para>
/// 【为什么不建 <see cref="Application"/> 来取主题资源】测试进程里创建 Application 会把
/// <c>Application.Current</c> 钉在那个 STA 线程上，其它视图模型（如调试器）用它做
/// <c>Dispatcher.BeginInvoke</c>，于是全部动作被投递到一条没有消息泵的线程上，
/// 表现为"一堆与本次改动无关的测试忽然失败"。这里改成把主题字典读进来、显式传解析器。
/// </para>
/// </remarks>
public sealed class QuickInfoVisualTests
{
    private static readonly QuickInfoResult ConsoleInfo = new(
        "System.Console",
        0,
        "Console".Length,
        "表示控制台应用程序的标准输入、输出和错误流。此类不能被继承。",
        "Class",
        "System.Console",
        "System",
        "System.Private.CoreLib");

    [Fact]
    public void QuickInfoRendersSignatureAndDocumentationInBothThemes()
    {
        var light = RenderWithTheme("LightTheme");
        var dark = RenderWithTheme("DarkTheme");

        Assert.True(light.PixelWidth > 240, $"浮层宽度只有 {light.PixelWidth}px，签名或摘要没被排出来。");
        Assert.True(Brightness(light) > 200, $"浅色主题下的浮层背景不是浅色（亮度 {Brightness(light):F0}）。");
        Assert.True(Brightness(dark) < 90, $"深色主题下的浮层背景不是深色（亮度 {Brightness(dark):F0}）。");
    }

    /// <summary>没有文档注释的符号只排签名，不应该留出一条空白分隔线与空的摘要块。</summary>
    [Fact]
    public void QuickInfoWithoutDocumentationStaysCompact()
    {
        var documented = Render("LightTheme", ConsoleInfo, "quickinfo-light.png");
        var bare = Render("LightTheme", ConsoleInfo with { Documentation = null }, "quickinfo-light-nodoc.png");

        Assert.True(
            bare.PixelHeight < documented.PixelHeight,
            $"无文档的浮层高度 {bare.PixelHeight} 未小于有文档的 {documented.PixelHeight}。");
    }

    private static BitmapSource RenderWithTheme(string theme) =>
        Render(theme, ConsoleInfo, $"quickinfo-{theme.Replace("Theme", string.Empty, StringComparison.Ordinal).ToLowerInvariant()}.png");

    private static BitmapSource Render(string theme, QuickInfoResult info, string evidenceName)
    {
        BitmapSource? result = null;
        RunOnSta(() =>
        {
            var resources = LoadTheme(theme);

            var view = QuickInfoPopup.BuildContentForTest(
                info,
                key => resources[key] as Brush ?? Fallback(key));

            view.Measure(new Size(640, double.PositiveInfinity));
            view.Arrange(new Rect(0, 0, Math.Ceiling(view.DesiredSize.Width), Math.Ceiling(view.DesiredSize.Height)));
            view.UpdateLayout();

            var bitmap = new RenderTargetBitmap(
                Math.Max(1, (int)Math.Ceiling(view.ActualWidth)),
                Math.Max(1, (int)Math.Ceiling(view.ActualHeight)),
                96,
                96,
                PixelFormats.Pbgra32);
            bitmap.Render(view);
            bitmap.Freeze();

            SaveEvidence(bitmap, evidenceName);
            result = bitmap;
        });

        Assert.NotNull(result);
        return result!;
    }

    private static Brush Fallback(string key) => key switch
    {
        "CompletionPopupBackgroundBrush" => Brushes.White,
        "ForegroundBrush" => Brushes.Black,
        _ => Brushes.Gray,
    };

    /// <summary>
    /// 读一份主题资源字典。
    /// </summary>
    /// <remarks>
    /// 不用 <c>pack://application:,,,</c> 绝对 URI：那个 scheme 由 WPF 的 Application 初始化时注册，
    /// 测试进程里没有 Application，<see cref="Uri"/> 会把 <c>,,,</c> 当成端口号解析而直接抛异常。
    /// 指好 <see cref="Application.ResourceAssembly"/> 后用相对 URI，WPF 会自己走资源解析。
    /// </remarks>
    private static ResourceDictionary LoadTheme(string theme)
    {
        Application.ResourceAssembly ??= typeof(QuickInfoPopup).Assembly;
        return new ResourceDictionary
        {
            Source = new Uri($"/LinqCode.UI;component/Themes/{theme}.xaml", UriKind.Relative),
        };
    }

    /// <summary>平均亮度：判断"这层背景是浅色还是深色"，比比对单个像素更抗抗锯齿。</summary>
    private static double Brightness(BitmapSource bitmap)
    {
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);

        double total = 0;
        var count = 0;
        for (var index = 0; index < pixels.Length; index += 4)
        {
            total += (0.114 * pixels[index]) + (0.587 * pixels[index + 1]) + (0.299 * pixels[index + 2]);
            count++;
        }

        return count == 0 ? 0 : total / count;
    }

    private static void SaveEvidence(BitmapSource bitmap, string fileName)
    {
        try
        {
            var directory = Path.Combine(RepositoryRoot(), "artifacts", "screens");
            Directory.CreateDirectory(directory);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(directory, fileName));
            encoder.Save(stream);
        }
        catch (IOException)
        {
            // 证据文件落盘失败不该让验收测试变红：断言看的是内存里的位图。
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LinqCode.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? AppContext.BaseDirectory;
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new InvalidOperationException("离屏渲染失败：" + failure.Message, failure);
        }
    }
}
