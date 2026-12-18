using System.Globalization;
using System.Text;
using LINQPad;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 脚本侧 <c>Util</c> 帮助 API 的契约：写哪种结果块、返回值是什么、哪些输入必须拒绝。
/// </summary>
/// <remarks>
/// 与 <c>ChartExtensionsTests</c> 同一套路：用捕获回调断言，不启动查询会话。
/// </remarks>
public sealed class UtilHelpersTests
{
    private static List<ResultChunk> Capture(Action action)
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("query-util", chunks.Add);
        var previous = ResultsWriter.Current;
        ResultsWriter.Current = writer;
        try
        {
            action();
        }
        finally
        {
            ResultsWriter.Current = previous;
        }

        return chunks;
    }

    [Fact]
    public void RawHtmlEmitsTheMarkupVerbatim()
    {
        var chunks = Capture(() => Util.RawHtml("<b>加粗</b>", "HTML"));

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Html, chunk.Kind);
        Assert.Equal("<b>加粗</b>", chunk.Html);
        // 不转义是这一项的语义：RawHtml 的信任边界与查询代码相同。
        // 但同一块必须带一份纯文本：终端与降级面板没有 DOM，只能靠它，
        // 缺了 Text 就会把标记原样打出来（见审计 §9 N1）。
        Assert.Equal("加粗", chunk.Text);
        Assert.Equal("HTML", chunk.Title);
    }

    [Fact]
    public void RawHtmlIgnoresEmptyMarkup()
    {
        Assert.Empty(Capture(() => Util.RawHtml("   ")));
    }

    [Fact]
    public void CmdPrintsOutputAndReturnsStdoutLines()
    {
        var chunks = Capture(() =>
        {
            var lines = Util.Cmd("echo hello");

            Assert.Equal(["hello"], lines);
        });

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Text, chunk.Kind);
        Assert.Equal("Cmd", chunk.Title);
        Assert.Contains("hello", chunk.Text, StringComparison.Ordinal);
    }

    /// <summary>子进程按自己的代码页写字节，读回来不能是一串「�」。</summary>
    /// <remarks>
    /// 修前在中文 Windows 上 <c>cmd.exe</c> 写 936 而读取端按 UTF-8 解码，中文全变替换符；
    /// ASCII 一直是正常的，所以只有非 ASCII 用例能钉住这条（见审计 §10 N10）。
    /// 西欧/英文 Windows 的 OEM 代码页装不下中文，子进程只能写出 <c>?</c>（子进程丢字，不是解码错），
    /// 因此逐字相等只在代码页装得下时要求，任何平台都必须满足「不含替换符」。
    /// </remarks>
    [Fact]
    public void CmdDecodesNonAsciiOutputFromTheChildProcess()
    {
        var lines = Util.Cmd("echo 中文输出");

        var line = Assert.Single(lines);
        Assert.DoesNotContain('\uFFFD', line);
        if (OperatingSystem.IsWindows())
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        var consoleCodePage = OperatingSystem.IsWindows()
            ? Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            : Encoding.UTF8;
        if (consoleCodePage.GetString(consoleCodePage.GetBytes("中文输出")) is "中文输出")
        {
            Assert.Equal("中文输出", line);
        }
    }

    /// <summary>给了时限就要按时限返回，不能等命令自己跑完；超时后必须把子进程结束掉。</summary>
    /// <remarks>
    /// 不能用 <c>ping</c>/<c>timeout</c> 这类外部程序：门禁刻意把 <c>System32</c> 从 PATH 里去掉，
    /// 它们在测试进程里根本不存在（实测子进程报「'ping' 不是内部或外部命令」，35 ms 就退出）。
    /// 这里用 cmd 的内建忙等循环（20M 次约 19 秒）与 <c>sleep</c>，都不依赖外部可执行文件。
    /// </remarks>
    [Fact]
    public void CmdWithTimeoutKillsTheCommandInsteadOfWaitingForever()
    {
        var slow = OperatingSystem.IsWindows()
            ? "for /l %i in (1,1,20000000) do @rem"
            : "sleep 15";

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var exception = Assert.Throws<TimeoutException>(() =>
            Capture(() => Util.Cmd(slow, timeout: TimeSpan.FromMilliseconds(300))));
        watch.Stop();

        Assert.Contains("0.3 秒", exception.Message, StringComparison.Ordinal);
        Assert.Contains("进程树", exception.Message, StringComparison.Ordinal);
        // 只断言「抛了」是不够的：等满 19 秒再抛也算绿。给启动 + Kill + 2 秒收尾留余量。
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"实际耗时 {watch.Elapsed}");
    }

    /// <summary>不传时限时保持参考实现的行为：一直等，不会因为新增参数而变成「默认超时」。</summary>
    [Fact]
    public void CmdWithoutTimeoutKeepsWaiting()
    {
        // echo 在 cmd /c 与 sh -c 下都可用，刚好还验证了「1 个实参」的调用形态没被新参数挤坏。
        var lines = Util.Cmd("echo still-here");

        Assert.Equal(["still-here"], lines);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("not a url")]
    public void OpenUrlRejectsAnythingButHttp(string url)
    {
        // 放行 file:/自定义 scheme 等于让脚本用一次调用拉起本机程序；
        // 这里必须在 Process.Start 之前拦住。
        Assert.Throws<ArgumentException>(() => Util.OpenUrl(url));
    }

    [Fact]
    public void DumpRecordsTheCallerLineForScrollMapping()
    {
        var chunks = Capture(() => 42.Dump());

        var line = Assert.Single(chunks).SourceLine;
        Assert.True(line > 0, "Dump 必须带上 [CallerLineNumber]，否则「从编辑器滚动结果」无处可去。");
    }

    [Fact]
    public void HorizontalRunPutsValuesSideBySideInOneHtmlBlock()
    {
        var chunks = Capture(() => Util.HorizontalRun(true, "北岸书店", 42));

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Html, chunk.Kind);
        // 横向排列靠内联 flex：导出 HTML 时没有结果区样式表，靠类名排版会塌成一列。
        Assert.Contains("lp-hrun", chunk.Html, StringComparison.Ordinal);
        Assert.Contains("display:flex", chunk.Html, StringComparison.Ordinal);
        Assert.Contains("gap:16px", chunk.Html, StringComparison.Ordinal);
        Assert.Contains("北岸书店", chunk.Html, StringComparison.Ordinal);
        Assert.Contains("42", chunk.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void VerticalRunEmitsEachValueAsItsOwnBlock()
    {
        var chunk = Assert.Single(Capture(() => Util.VerticalRun("第一行", "第二行")));

        Assert.Contains("lp-vrun", chunk.Html, StringComparison.Ordinal);
        // 两个值各包一层 lp-run-item，Arc 端解析后就是上下两块。
        Assert.Equal(2, CountOf(chunk.Html!, "lp-run-item"));
    }

    [Fact]
    public void ImageEmbedsTheBytesAsDataUri()
    {
        byte[] pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        var chunk = Assert.Single(Capture(() => Util.Image(pngSignature)));

        Assert.Contains("data:image/png;base64,", chunk.Html, StringComparison.Ordinal);
        Assert.Contains(Convert.ToBase64String(pngSignature), chunk.Html, StringComparison.Ordinal);
        Assert.Equal("[图片]", chunk.Text);
    }

    [Fact]
    public void ImageKeepsPlainTextWhenPlainTextGenerationIsOff()
    {
        var chunks = new List<ResultChunk>();
        var options = FormatOptions.Default with { EmitPlainText = false };
        var writer = new ResultsWriter("query-image", chunks.Add, options);
        var previous = ResultsWriter.Current;
        ResultsWriter.Current = writer;
        try
        {
            Util.Image([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        }
        finally
        {
            ResultsWriter.Current = previous;
        }

        Assert.Equal("[图片]", Assert.Single(chunks).Text);
    }

    [Fact]
    public void ImageRejectsUnknownFormatsAndEmptyData()
    {
        // 不明格式宁可报错，也不要让浏览器对着乱码画一个裂图。
        Assert.Throws<ArgumentException>(() => Util.Image([0x00, 0x01, 0x02]));
        Assert.Throws<ArgumentException>(() => Util.Image(Array.Empty<byte>()));
    }

    [Fact]
    public void ImageRejectsRemoteSources()
    {
        // 出网只允许 AI 与 NuGet：远程图片地址既不该下载，也不该被悄悄忽略。
        Assert.Throws<ArgumentException>(() => Util.Image(new Uri("https://example.com/a.png")));
        Assert.Throws<FileNotFoundException>(() => Util.Image("https://example.com/a.png"));
    }

    [Fact]
    public void OversizedImageDegradesToATextNote()
    {
        // 上限存在的意义：同一份结果会同时存在于结果块、跨进程载荷与 WebView 文档里，
        // 一张几百 MB 的图能把三份副本叠成 GB 级常驻内存。超限必须是「降级成一行」，
        // 而不是抛异常把整段脚本连坐。
        //
        // 用稀疏文件而不是 new byte[32MB]：这条测的是「先看长度再读」，真去分配一个 32 MB 数组
        // 反而会在满载并行跑测试时把内存压力转嫁给别人（也会掩盖被测行为）。
        var path = Path.Combine(Path.GetTempPath(), $"lp-util-image-{Guid.NewGuid():N}.png");
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        {
            stream.SetLength(ImagePayload.MaxBytes + 1);
            stream.Write([0x89, 0x50, 0x4E, 0x47]);
        }

        try
        {
            var chunk = Assert.Single(Capture(() => Util.Image(path)));

            Assert.Null(chunk.Html);
            Assert.Contains("图片过大", chunk.Text, StringComparison.Ordinal);
            Assert.Contains("上限 32 MB", chunk.Text, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ImagePayloadLimitsAreSharedByBothSides()
    {
        // 写入侧（Runtime）与解析侧（Arc）读同一份上限：两处各写一个数字，
        // 迟早出现「脚本愿意发、界面不愿意收」的错位。
        Assert.Equal(32 * 1024 * 1024, ImagePayload.MaxBytes);
        Assert.True(ImagePayload.DecodedUpperBound(ImagePayload.MaxBytes / 3 * 4) <= ImagePayload.MaxBytes);
        Assert.Contains("32 MB", ImagePayload.DescribeLimit(ImagePayload.MaxBytes + 1), StringComparison.Ordinal);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
