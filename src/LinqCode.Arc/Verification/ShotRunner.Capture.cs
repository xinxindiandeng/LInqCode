using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using LinqCode.Arc.Services;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Shell;
using TKCode.Arc;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{

    private static void Capture(MainWindow window, ShellViewModel shell, string path, bool dark, Action<string> note)
    {
        var size = new Size(window.Width, window.Height);

        // 先排一次：切标签只改 IsVisible，而 Panel 只排可见子元素，
        // 刚切过来的面板 Bounds 还是 0x0，必须先把宽高量出来。
        Layout(window, size);

        // 换主题走两条路：Arc 的 Appearance 决定控件外观，窗口把 RequestedThemeVariant 切过去，
        // AvaloniaEdit 的默认前景色与自绘样式才跟着变。只做一半，界面会有一半停在旧主题里。
        //
        // 这里先切到相反外观再切回来（正好是两次「整棵重绘」）：
        // headless 的 Skia 表面帧间不清屏，合成器只重画它认为脏的区域；
        // 刚可见的面板在它看来「没有变化」，不重画就留着上一个标签的像素——
        // 截出来的图内容还是上一个标签，文件名和时间戳却都是新的。
        ApplyTheme(shell, !dark, window);
        ApplyTheme(shell, dark, window);

        // 主题重刷后再排一次：资源变化会改字号/内边距，宽高可能变。
        Layout(window, size);
        Dispatcher.UIThread.RunJobs();

        var frame = window.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("离屏渲染没有返回帧。");
        frame.Save(path, PngBitmapEncoderOptions.Default);
        note($"{(dark ? "dark" : "light")}: {frame.PixelSize}");

        static void Layout(MainWindow window, Size size)
        {
            window.Measure(size);
            window.Arrange(new Rect(size));
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        static void ApplyTheme(ShellViewModel shell, bool dark, MainWindow window)
        {
            shell.Settings.IsDarkTheme = dark;
            ArcTheme.Apply(theme => theme.Appearance(dark ? ArcAppearance.Dark : ArcAppearance.Light));
            window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            Dispatcher.UIThread.RunJobs();
        }
    }


    private static void CaptureWindow(Window window, string path, Action<string> note)
    {
        ArcTheme.Apply(theme => theme.Appearance(ArcAppearance.Light));
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = ThemeVariant.Light;
        }

        window.Show();
        Dispatcher.UIThread.RunJobs();

        // 表数据窗口在 Opened 里异步取数：只泵一轮消息会拍到空网格。
        for (var pump = 0; pump < 20; pump++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }

        var size = new Size(window.Width, window.Height);
        window.Measure(size);
        window.Arrange(new Rect(size));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var frame = window.CaptureRenderedFrame()
            ?? throw new InvalidOperationException($"离屏渲染没有返回帧：{path}");
        frame.Save(path, PngBitmapEncoderOptions.Default);
        note($"{Path.GetFileName(path)}: {frame.PixelSize}");

        window.Close();
        Dispatcher.UIThread.RunJobs();
    }


    /// <summary>从 PNG 头里读出宽高（IHDR 固定位于文件第 8 字节起的第一个块）。</summary>
    /// <remarks>
    /// 不解码像素：这里要证明的是「位图按 720×420 生成」，尺寸写在 IHDR 里就是真值；
    /// 解码整张图只会让截图脚本多花几十毫秒，还依赖渲染后端。
    /// </remarks>
    private static (int Width, int Height) ReadPngSize(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 24 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
        {
            throw new InvalidOperationException($"不是 PNG 文件：{path}");
        }

        static int ReadInt32(byte[] buffer, int offset) =>
            (buffer[offset] << 24) | (buffer[offset + 1] << 16) | (buffer[offset + 2] << 8) | buffer[offset + 3];

        return (ReadInt32(bytes, 16), ReadInt32(bytes, 20));
    }
}
