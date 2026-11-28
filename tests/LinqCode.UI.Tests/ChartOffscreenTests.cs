using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.UI.Results;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// WPF 端图表的离屏证据：结果区那份 HTML 的原件、WPF 绘制设备出的位图、交互消息的状态回读。
/// </summary>
/// <remarks>
/// 【为什么不截 WebView】WPF 的结果区是 WebView2 里的静态 HTML，它没有整页导出 API，
/// 单测里也起不来（要真窗口 + 运行时 + 消息泵）。硬截可见区还会把页签条与滚动条一起截进去，
/// 尺寸随机器变 —— 那种图既不能当断言、也不好当证据。
/// <para>
/// 所以把「WPF 结果区长什么样」拆成三件都能查的东西：
/// <list type="number">
/// <item>真正喂给 WebView 的 HTML 全文落盘（浏览器直接打开就是结果区本身）；</item>
/// <item>同一套画法在 WPF 位图设备（<c>WpfChartCanvas</c>）上的输出，按交互状态各出一张；</item>
/// <item>一条交互消息喂进去之后读回的 <see cref="ChartViewState"/> —— 与 Arc <c>--shot</c>
/// 读回 <c>hidden/zoom</c> 是同一个判据：<b>不靠像素猜线有没有被藏</b>。</item>
/// </list>
/// </para>
/// </remarks>
public sealed class ChartOffscreenTests
{
    private const double Width = 720;
    private const double Height = 280;

    // ------------------------------------------------------------------ 结果区文档

    [Fact]
    public void ResultsDocumentIsWrittenForBrowsersToOpen()
    {
        var states = new List<ChartViewState>();
        var html = ResultsView.BuildDocument([ChartChunk()], dark: false, running: false, states);

        // 这份字符串就是 WPF 交给 WebView 的那一份：交互脚本、编号、坐标基准缺一不可。
        Assert.Contains("<svg", html);
        Assert.Contains("data-chart=\"0\"", html);
        Assert.Contains("window.lpApplyChart", html);
        Assert.Contains("data-w=\"720\"", html);
        Assert.Single(states);

        SaveText("wpf-results-chart.html", html);
    }

    [Fact]
    public void SavedDocumentShowsHiddenSeriesAsGreyedLegendEntry()
    {
        // 模拟「用户点了图例第一项」之后的那一版文档：状态是喂进去的，
        // 不是「先渲染再改状态表」——重建文档本来就会把状态表清空（换结果即复位）。
        var hidden = ChartInteraction.Toggle(ChartViewState.Default, 0);
        var html = ResultsView.BuildDocument(
            [ChartChunk()],
            dark: false,
            running: false,
            new List<ChartViewState>(),
            initialStates: [hidden]);

        // 隐藏项仍在图例里（否则点不回来），只是色块透明度降到 0.3。
        Assert.Contains("fill-opacity=\"0.3\"", html);

        SaveText("wpf-results-chart-hidden.html", html);
    }

    [Fact]
    public void DarkDocumentCarriesDarkPalette()
    {
        var light = ResultsView.BuildDocument([ChartChunk()], dark: false, running: false, new List<ChartViewState>());
        var dark = ResultsView.BuildDocument([ChartChunk()], dark: true, running: false, new List<ChartViewState>());

        // 主题必须是参数而不是「读环境」：否则同一份证据在别人的机器上是另一种配色。
        Assert.Contains("data-theme=\"light\"", light);
        Assert.Contains("data-theme=\"dark\"", dark);
        Assert.Contains(ChartPalette.Light[0], light);
        Assert.Contains(ChartPalette.Dark[0], dark);
        Assert.DoesNotContain(ChartPalette.Light[0], dark);
    }

    // ------------------------------------------------------------------ 嵌套折叠

    [Fact]
    public void NestedDumpDocumentShowsCollapsedPlaceholder()
    {
        // 折叠是「同一份 HTML 换一种拼法」：WebView 里看到的占位与 Arc 端读到的单元格文本
        // 来自内核同一个函数，所以这份落盘文件同时也是「Arc 看到的那一格长什么样」的对照。
        var html = ResultsView.BuildDocument(
            [DumpChunk(NestedHtml)],
            dark: false,
            running: false,
            new List<ChartViewState>(),
            nestingLevel: 0);

        Assert.Contains("<span class=\"lp-collapsed\" data-lp-nest=\"1\">客户 {2}</span>", html);
        Assert.DoesNotContain("张三", html);

        // 样式不能漏：没有这条规则，占位就是一段普通正文，看不出「这里被折叠了」。
        Assert.Contains(".lp-collapsed{", html);

        SaveText("wpf-results-nested-collapsed.html", html);
    }

    [Fact]
    public void ExpandedDocumentKeepsTheWholeDump()
    {
        var html = ResultsView.BuildDocument([DumpChunk(NestedHtml)], dark: false, running: false, new List<ChartViewState>());

        Assert.Contains("张三", html);
        Assert.DoesNotContain("lp-collapsed\"", html);

        SaveText("wpf-results-nested.html", html);
    }

    [Fact]
    public void PrecomputedNestingHtmlIsUsedInsteadOfRefolding()
    {
        // 结果区把「折叠后的块」缓起来（流式每 60ms 重建一次，重折等于每 60ms 解析一遍大 Dump）。
        // 这里的哨兵串证明命中的是缓存，而不是又走了一次 ResultNesting.Apply。
        var chunk = DumpChunk(NestedHtml);
        var nested = new Dictionary<ResultChunk, string>(ReferenceEqualityComparer.Instance)
        {
            [chunk] = "<div class=\"lp-dump\">CACHED</div>",
        };

        var html = ResultsView.BuildDocument(
            [chunk],
            dark: false,
            running: false,
            new List<ChartViewState>(),
            nestingLevel: 0,
            nestedHtml: nested);

        Assert.Contains("CACHED", html);
        Assert.DoesNotContain("lp-collapsed\"", html);
    }

    // ------------------------------------------------------------------ 位图

    [Fact]
    public void WpfCanvasPaintsEveryViewState()
    {
        var (plain, hidden, zoomed) = RunOnSta(() =>
        {
            var a = Paint(ChartViewState.Default, "wpf-chart-plain.png");
            var b = Paint(ChartInteraction.Toggle(ChartViewState.Default, 0), "wpf-chart-legend-hidden.png");
            var c = Paint(new ChartViewState { Zoom = 1.75, Anchor = 0.5 }, "wpf-chart-zoom.png");
            return (a, b, c);
        });

        // 底色铺满：位图必须不透明，否则贴到结果区深色背景上只剩几根线。
        AssertColor(plain.Pixels, Width, 2, 2, 0xFF, 0xFF, 0xFF);

        // 系列 0 的颜色要真的落在图上（两条线都画着）。
        var series0 = CountNear(plain.Pixels, ChartPalette.Light[0]);
        Assert.True(series0 > 300, $"原始图上找不到系列色 {ChartPalette.Light[0]}，只数到 {series0} 个像素");

        // 隐藏第一项之后：线没了，只剩 0.3 透明度的图例色块 —— 同色像素必须大幅下降。
        // 这条断言就是「藏起来的线」与「根本没画」的区别：像素上两者一样，但计数差一个量级。
        var hiddenSeries0 = CountNear(hidden.Pixels, ChartPalette.Light[0]);
        Assert.True(
            hiddenSeries0 * 2 < series0,
            $"隐藏后系列色仍有 {hiddenSeries0} 个像素（原 {series0}），线看起来没被藏起来");

        // 放大后图元位置变了：与原始图的像素差异必须可测。
        var diff = CountDifferent(plain.Pixels, zoomed.Pixels);
        Assert.True(diff > 2000, $"放大 1.75 倍后只有 {diff} 个像素变化，纵轴看起来没动");
    }

    // ------------------------------------------------------------------ 交互消息

    [Fact]
    public void ToggleMessageHidesTheSeriesAndRerendersTheSameSvg()
    {
        var spec = LineSpec();
        var specs = new List<ChartSpec?> { spec };
        var states = new List<ChartViewState> { ChartViewState.Default };
        var item = ChartGeometry.Compute(spec, Width, Height).LegendItems[1];

        var outcome = ResultsView.HandleChartMessage(
            Message("toggle", CenterX(item), CenterY(item)),
            specs,
            states,
            dark: false);

        Assert.NotNull(outcome);
        Assert.Contains(item.SeriesIndex, outcome!.State.HiddenSeries);
        Assert.Equal(item.SeriesIndex, states[0].HiddenSeries.Single());

        // 回写的 SVG 必须就是「内核按新状态画的那一段」——不是随手拼的空串、也不是旧状态。
        var expected = ChartSvg.Render(
            spec, Width, Height, ChartPalette.For(false), "#1F1F1F", "#FFFFFF", outcome.State);
        Assert.Equal(expected, outcome.SvgMarkup);
    }

    [Fact]
    public void ZoomMessageMultipliesByOneStep()
    {
        var spec = LineSpec();
        var states = new List<ChartViewState> { ChartViewState.Default };

        var outcome = ResultsView.HandleChartMessage(
            Message("zoom", Width / 2, Height / 2, delta: 1),
            new List<ChartSpec?> { spec },
            states,
            dark: false);

        Assert.NotNull(outcome);
        Assert.Equal(ChartInteraction.FactorFor(1), outcome!.State.Zoom, 3);
        Assert.Equal(1.15, outcome.State.Zoom, 3);
        Assert.NotNull(outcome.SvgMarkup);
    }

    [Fact]
    public void ResetMessageClearsHiddenAndZoom()
    {
        var spec = LineSpec();
        var states = new List<ChartViewState>
        {
            new() { Zoom = 3, Anchor = 0.2, HiddenSeries = new HashSet<int> { 1 } },
        };

        var outcome = ResultsView.HandleChartMessage(
            "{\"kind\":\"chart\",\"id\":0,\"action\":\"reset\"}",
            new List<ChartSpec?> { spec },
            states,
            dark: false);

        Assert.NotNull(outcome);
        Assert.True(outcome!.State.IsDefault);
        Assert.Empty(states[0].HiddenSeries);
        Assert.Equal(1, states[0].Zoom);
    }

    [Fact]
    public void ClickOnADataPointAsksTheHostToInsertTheCategory()
    {
        var spec = LineSpec();
        var marker = ChartGeometry.Compute(spec, Width, Height).Markers.First(m => m.Label == "一月");

        var outcome = ResultsView.HandleChartMessage(
            Message("toggle", marker.X, marker.Y),
            new List<ChartSpec?> { spec },
            new List<ChartViewState> { ChartViewState.Default },
            dark: false);

        Assert.NotNull(outcome);
        Assert.Equal("\"一月\"", outcome!.DrillDown?.Text);

        // 下钻不改视图：既不换 SVG，也不动状态（重画会让滚动位置抖一下）。
        Assert.Null(outcome.SvgMarkup);
        Assert.True(outcome.State.IsDefault);
    }

    [Fact]
    public void CtrlClickAsksForTheValueInsteadOfTheCategory()
    {
        var spec = LineSpec();
        var marker = ChartGeometry.Compute(spec, Width, Height).Markers.First(m => m.Label == "二月");

        var outcome = ResultsView.HandleChartMessage(
            Message("toggle", marker.X, marker.Y, ctrl: true),
            new List<ChartSpec?> { spec },
            new List<ChartViewState> { ChartViewState.Default },
            dark: false);

        // 数值不带千分位、不受文化影响：直接拼进脚本里能编译。
        Assert.Equal(marker.Value.ToString("0.###", CultureInfo.InvariantCulture), outcome!.DrillDown?.Text);
    }

    [Fact]
    public void BrokenOrOutOfRangeMessagesAreIgnored()
    {
        var specs = new List<ChartSpec?> { LineSpec() };
        var states = new List<ChartViewState> { ChartViewState.Default };

        Assert.Null(ResultsView.HandleChartMessage("not json", specs, states, false));
        Assert.Null(ResultsView.HandleChartMessage("{\"kind\":\"chart\",\"id\":7,\"action\":\"reset\"}", specs, states, false));
        Assert.Null(ResultsView.HandleChartMessage("{\"kind\":\"grid\",\"id\":0,\"action\":\"reset\"}", specs, states, false));
        Assert.Null(ResultsView.HandleChartMessage("{\"kind\":\"chart\",\"id\":0,\"action\":\"nope\"}", specs, states, false));

        // 点了图例与数据点之外的地方：既不换 SVG 也不改状态。
        Assert.Null(ResultsView.HandleChartMessage(Message("toggle", 1, 1), specs, states, false));
        Assert.True(states[0].IsDefault);
    }

    // ------------------------------------------------------------------ 数据与工具

    private sealed record Painted(byte[] Pixels);

    private static ChartSpec LineSpec() => new(
        "月度订单",
        ChartKind.Line,
        [
            new ChartSeries("上海",
            [
                new ChartPoint("一月", 120), new ChartPoint("二月", 180), new ChartPoint("三月", 150),
            ]),
            new ChartSeries("成都",
            [
                new ChartPoint("一月", 90), new ChartPoint("二月", 140), new ChartPoint("三月", 210),
            ]),
        ]);

    /// <summary>一段三层嵌套的 Dump（订单 → 客户 → 地址），与运行时格式化器的真实输出同形。</summary>
    private const string NestedHtml = """
        <div class="lp-dump"><table class="lp-table" data-lp-name="订单"><tr><th>订单</th><th>Value</th></tr><tr><td class="lp-key">Id</td><td><span class="lp-number">1</span></td></tr><tr><td class="lp-key">客户</td><td><table class="lp-table" data-lp-name="客户"><tr><th>客户</th><th>Value</th></tr><tr><td class="lp-key">Name</td><td><span class="lp-string">张三</span></td></tr><tr><td class="lp-key">地址</td><td><table class="lp-table" data-lp-name="地址"><tr><th>地址</th><th>Value</th></tr><tr><td class="lp-key">City</td><td><span class="lp-string">成都</span></td></tr></table></td></tr></table></td></tr></table></div>
        """;

    private static ResultChunk DumpChunk(string html) => new(
        "query-1",
        1,
        ResultPayloadKind.Html,
        "订单",
        null,
        html,
        null,
        DateTimeOffset.Now);

    private static ResultChunk ChartChunk() => new(
        "query-1",
        1,
        ResultPayloadKind.Chart,
        "月度订单",
        null,
        null,
        null,
        DateTimeOffset.Now,
        Chart: LineSpec());

    private static string Message(string action, double x, double y, double? delta = null, bool ctrl = false)
    {
        var builder = new StringBuilder()
            .Append("{\"kind\":\"chart\",\"id\":0,\"action\":\"").Append(action).Append('"')
            .Append(",\"x\":").Append(Number(x))
            .Append(",\"y\":").Append(Number(y))
            .Append(",\"ctrl\":").Append(ctrl ? "true" : "false");

        if (delta is { } value)
        {
            builder.Append(",\"delta\":").Append(Number(value));
        }

        return builder.Append('}').ToString();
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static double CenterX(ChartLegendItem item) => (item.Rect.X + item.Rect.Right) / 2;

    private static double CenterY(ChartLegendItem item) => (item.Rect.Y + item.Rect.Bottom) / 2;

    private static Painted Paint(ChartViewState state, string fileName)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var canvas = new WpfChartCanvas(context, Width, Height);
            ChartPainter.Paint(
                canvas,
                LineSpec(),
                ChartPalette.For(false),
                ChartExport.ForegroundFor(false),
                ChartExport.BackgroundFor(false),
                state: state);
        }

        var bitmap = new RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);

        SaveBitmap(bitmap, fileName);
        return new Painted(pixels);
    }

    private static void AssertColor(byte[] pixels, double width, int x, int y, byte r, byte g, byte b)
    {
        var offset = ((y * (int)width) + x) * 4;
        // Pbgra32 预乘：不透明像素的 BGRA 就是原色。
        Assert.Equal((b, g, r), (pixels[offset], pixels[offset + 1], pixels[offset + 2]));
        Assert.Equal(255, pixels[offset + 3]);
    }

    /// <summary>数一数图上有多少像素落在某个十六进制色附近（容差 28 吃掉反锯齿边缘）。</summary>
    private static int CountNear(byte[] pixels, string hex)
    {
        var (r, g, b) = Rgb(hex);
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

    private static int CountDifferent(byte[] left, byte[] right)
    {
        var count = 0;
        for (var i = 0; i < left.Length; i += 4)
        {
            if (Math.Abs(left[i] - right[i]) > 8
                || Math.Abs(left[i + 1] - right[i + 1]) > 8
                || Math.Abs(left[i + 2] - right[i + 2]) > 8)
            {
                count++;
            }
        }

        return count;
    }

    private static (byte R, byte G, byte B) Rgb(string hex) => (
        Convert.ToByte(hex.Substring(1, 2), 16),
        Convert.ToByte(hex.Substring(3, 2), 16),
        Convert.ToByte(hex.Substring(5, 2), 16));

    private static void SaveBitmap(BitmapSource bitmap, string fileName)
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 证据落盘失败不该让验收测试变红：断言看的是内存里的像素。
        }
    }

    private static void SaveText(string fileName, string text)
    {
        try
        {
            var directory = Path.Combine(RepositoryRoot(), "artifacts", "screens");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, fileName), text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
            throw new InvalidOperationException("WPF 图表离屏渲染失败：" + failure.Message, failure);
        }

        return result!;
    }
}
