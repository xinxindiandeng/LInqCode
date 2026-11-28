using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinqCode.Core.Charts;
using LinqCode.UI.Results;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// WPF 端 PNG 导出的验收：断的是「文件真的是一张画过的位图」，不是「方法没抛异常」。
/// </summary>
/// <remarks>
/// 【为什么要解回像素】导出这段最容易出现的假绿是「文件写了、尺寸对了、里面全白」：
/// 图标/字体资源没解析、布局尺寸传 0、绘制被裁掉，都会产出这样一个能打开的空白 PNG。
/// 所以这里按 PNG 签名、按像素尺寸、按背景色与系列色逐项断，缺一样都算失败。
/// <para>
/// 【为什么自己起 STA 线程】<see cref="RenderTargetBitmap"/> 要求 STA；测试进程默认 MTA。
/// 不起 <c>Application</c>（理由见 <c>ExecutionLineVisualTests</c> 的说明），
/// 导出路径本来也不依赖应用级资源。
/// </para>
/// </remarks>
public sealed class ChartPngExportTests
{
    /// <summary>PNG 文件头：89 50 4E 47 0D 0A 1A 0A。少了它就是别的格式换了扩展名。</summary>
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public void PngHasSignatureDeclaredSizeAndPaintedPixels()
    {
        var path = TempPath("line.png");
        try
        {
            var bytes = RunOnSta(() => ChartPngExporter.Write(path, Sample(), dark: false));

            Assert.True(bytes > 2048, $"PNG 只有 {bytes} 字节，基本可以确定是空图");
            Assert.Equal(PngSignature, File.ReadAllBytes(path).Take(8).ToArray());

            var pixels = Decode(path, out var width, out var height);
            Assert.Equal(ChartExport.DefaultWidth, width);
            Assert.Equal(ChartExport.DefaultHeight, height);

            // 底色必须铺满：导出的图不能透明，否则贴到深色页面上只剩几根线。
            AssertColor(pixels, width, 2, 2, 0xFF, 0xFF, 0xFF);

            // 系列色必须真的落在图上：否则就是「背景铺了、数据没画」。
            Assert.True(
                CountNear(pixels, 0x2F, 0x6F, 0xEB) > 200,
                "图上找不到系列色 #2F6FEB 的像素，数据没画上去");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void DarkThemePaintsDarkBackground()
    {
        var path = TempPath("dark.png");
        try
        {
            RunOnSta(() => ChartPngExporter.Write(path, Sample(), dark: true));

            var pixels = Decode(path, out var width, out _);
            AssertColor(pixels, width, 2, 2, 0x1E, 0x1E, 0x1E);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EmptySpecStillWritesAnOpenableImage()
    {
        var path = TempPath("empty.png");
        try
        {
            RunOnSta(() => ChartPngExporter.Write(path, null, dark: false));

            // 空数据导出一张带提示的白图，比抛异常或写 0 字节文件合理。
            var pixels = Decode(path, out var width, out var height);
            AssertColor(pixels, width, 2, 2, 0xFF, 0xFF, 0xFF);
            Assert.True(CountNonBackground(pixels) > 0, "空图也应该有「没有可绘制的数据」这行字");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MultipleChartsAreWrittenWithZeroPaddedSuffixes()
    {
        var path = TempPath("many.png");
        var written = new List<string>();
        try
        {
            RunOnSta(() => written.AddRange(ChartPngExporter.WriteAll([Sample(), Sample()], path, dark: false)));

            Assert.Equal(new[] { "many-01.png", "many-02.png" }, written.Select(file => Path.GetFileName(file)).ToArray());
            Assert.All(written, file => Assert.True(File.Exists(file)));
            // 只写展开后的文件，不额外留一张没有序号的原名图。
            Assert.False(File.Exists(path));
        }
        finally
        {
            foreach (var file in written)
            {
                File.Delete(file);
            }
        }
    }

    // ------------------------------------------------------------------ 工具

    private static ChartSpec Sample() => new(
        "月度收入",
        ChartKind.Line,
        [new ChartSeries("华东", [new ChartPoint("一月", 120), new ChartPoint("二月", 180), new ChartPoint("三月", 150)])]);

    private static string TempPath(string name) =>
        Path.Combine(Path.GetTempPath(), "lp-chart-png-" + Guid.NewGuid().ToString("N"), name);

    private static byte[] Decode(string path, out int width, out int height)
    {
        using var stream = File.OpenRead(path);
        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        width = frame.PixelWidth;
        height = frame.PixelHeight;

        var stride = width * 4;
        var pixels = new byte[stride * height];
        frame.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static void AssertColor(byte[] pixels, int width, int x, int y, byte r, byte g, byte b)
    {
        var offset = ((y * width) + x) * 4;
        // Pbgra32 预乘：不透明像素的 BGR 就是原色。
        Assert.Equal((b, g, r), (pixels[offset], pixels[offset + 1], pixels[offset + 2]));
        Assert.Equal(255, pixels[offset + 3]);
    }

    private static int CountNear(byte[] pixels, byte r, byte g, byte b)
    {
        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (Math.Abs(pixels[i] - b) < 28 && Math.Abs(pixels[i + 1] - g) < 28 && Math.Abs(pixels[i + 2] - r) < 28)
            {
                count++;
            }
        }

        return count;
    }

    private static int CountNonBackground(byte[] pixels)
    {
        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] < 240 || pixels[i + 1] < 240 || pixels[i + 2] < 240)
            {
                count++;
            }
        }

        return count;
    }

    private static T RunOnSta<T>(Func<T> action)
    {
        var result = default(T);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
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
            throw new InvalidOperationException("PNG 导出失败：" + failure.Message, failure);
        }

        return result!;
    }

    private static void RunOnSta(Action action) => RunOnSta(() =>
    {
        action();
        return true;
    });
}
