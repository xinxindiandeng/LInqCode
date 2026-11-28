using Avalonia;
using Avalonia.Media.Imaging;
using LinqCode.Core.Charts;

namespace LinqCode.Arc.Rendering;

/// <summary>
/// 把图表写成一枚 PNG 文件（Avalonia 侧）。
/// </summary>
/// <remarks>
/// 光栅化交给平台的 <see cref="RenderTargetBitmap"/>，绘制指令仍来自内核
/// （<see cref="ChartExport.Paint"/>）—— 文件命名、尺寸、配色、图元顺序都在内核，
/// 这里只负责「开一块位图、把指令画上去、存成 PNG」。
/// <para>
/// 不用截屏（把控件 <c>Render</c> 到图上）而是重新画一遍：截图会带上悬浮高亮、滚动条、
/// 主题背景这些人眼在界面里看到、但不该出现在交付文件里的东西；重画才能保证导出的图与
/// SVG 完全同构（同样的 720×420、同样的白底或深底）。
/// </para>
/// </remarks>
internal static class ChartPngWriter
{
    /// <summary>写多张图；单张写 <paramref name="targetPath"/>，多张按 <c>-01</c> 序号展开。</summary>
    /// <returns>实际写出的文件路径（按图在结果里的出现顺序）。</returns>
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
    /// <returns>写出的字节数，便于状态栏报一句「已导出 1 张（12.4 KB）」。</returns>
    public static long Write(
        string path,
        ChartSpec? spec,
        bool dark,
        double width = ChartExport.DefaultWidth,
        double height = ChartExport.DefaultHeight)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // 尺寸取整：位图没有小数像素，四舍五入后再交给内核 —— 布局必须按最终像素尺寸算，
        // 否则最后一个刻度会被裁掉半个字。
        var pixelWidth = Math.Max((int)Math.Round(width), 120);
        var pixelHeight = Math.Max((int)Math.Round(height), 90);

        var bitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        {
            var canvas = new AvaloniaChartCanvas(context, pixelWidth, pixelHeight);
            ChartExport.Paint(canvas, spec, dark);
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        bitmap.Save(path, PngBitmapEncoderOptions.Default);
        return new FileInfo(path).Length;
    }
}
