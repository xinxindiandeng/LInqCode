using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinqCode.Core.Charts;

namespace LinqCode.UI.Results;

// 导出器：把 ChartSpec 画进 DrawingVisual 再编码成 PNG，用的是上面那块 WPF 画布。
/// <summary>
/// 把图表写成一枚 PNG 文件（WPF 侧）。
/// </summary>
/// <remarks>
/// 与 Avalonia 侧的 <c>ChartPngWriter</c> 职责完全对称：命名/尺寸/配色/顺序都在内核，
/// 这里只开一块 <see cref="RenderTargetBitmap"/>、把指令画上去、用平台编码器存盘。
/// 不做「截 WebView」——WebView2 没有把整页导成位图的 API，而截可见区域既拿不到
/// 720×420 的固定尺寸、也会把页签条与滚动条一起截进去。
/// </remarks>
internal static class ChartPngExporter
{
    /// <summary>写多张图；单张写 <paramref name="targetPath"/>，多张按 <c>-01</c> 序号展开。</summary>
    public static IReadOnlyList<string> WriteAll(
        IReadOnlyList<ChartSpec?> specs,
        string targetPath,
        bool dark,
        double width = ChartExport.DefaultWidth,
        double height = ChartExport.DefaultHeight)
    {
        var paths = ChartExport.ExpandTargets(specs.Count, targetPath, ChartExport.PngExtension);
        for (var i = 0; i < paths.Count; i++)
        {
            Write(paths[i], specs[i], dark, width, height);
        }

        return paths;
    }

    /// <summary>写单张。</summary>
    /// <returns>写出的字节数，便于状态栏报一句。</returns>
    public static long Write(
        string path,
        ChartSpec? spec,
        bool dark,
        double width = ChartExport.DefaultWidth,
        double height = ChartExport.DefaultHeight)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // 尺寸取整：位图没有小数像素，四舍五入后再交给内核 —— 布局必须按最终像素尺寸算。
        var pixelWidth = Math.Max((int)Math.Round(width), 120);
        var pixelHeight = Math.Max((int)Math.Round(height), 90);

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var canvas = new WpfChartCanvas(context, pixelWidth, pixelHeight);
            ChartExport.Paint(canvas, spec, dark);
        }

        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        return new FileInfo(path).Length;
    }
}
