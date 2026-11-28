using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

/// <summary>
/// 脚本里的 <c>Util</c> 门面：参考实现把常用脚本 API 挂在 <c>Util</c> 上，
/// 脚本从 <c>Util.Chart(...)</c> 切过来时不用改调用形态。
/// </summary>
/// <remarks>
/// 只做转发，图表逻辑仍在 <see cref="ChartExtensions"/> —— 两套入口落到同一条写入路径，
/// 不会出现「扩展方法修好了、门面还是旧行为」的分叉。
/// </remarks>
public static class Util
{
    /// <inheritdoc cref="ChartExtensions.Chart{T}(IEnumerable{T}, Func{T, object?}, Func{T, double}, string?, ChartKind)"/>
    public static IEnumerable<T> Chart<T>(
        IEnumerable<T> source,
        Func<T, object?> x,
        Func<T, double> y,
        string? title = null,
        ChartKind kind = ChartKind.Line) =>
        ChartExtensions.Chart(source, x, y, title, kind);

    /// <inheritdoc cref="ChartExtensions.Chart{T}(IEnumerable{T}, Func{T, object?}, Func{T, double}, Func{T, object?}, string?, ChartKind)"/>
    public static IEnumerable<T> Chart<T>(
        IEnumerable<T> source,
        Func<T, object?> x,
        Func<T, double> y,
        Func<T, object?> group,
        string? title = null,
        ChartKind kind = ChartKind.Line) =>
        ChartExtensions.Chart(source, x, y, group, title, kind);

    /// <inheritdoc cref="ChartExtensions.Chart(IEnumerable{double}, string?, ChartKind)"/>
    public static IEnumerable<double> Chart(
        IEnumerable<double> source,
        string? title = null,
        ChartKind kind = ChartKind.Line) =>
        ChartExtensions.Chart(source, title, kind);

    /// <inheritdoc cref="ChartExtensions.ChartSecondary{T}(IEnumerable{T}, Func{T, object?}, Func{T, double}, Func{T, double}, string, string?, string?, ChartKind)"/>
    public static IEnumerable<T> ChartSecondary<T>(
        IEnumerable<T> source,
        Func<T, object?> x,
        Func<T, double> y,
        Func<T, double> yRight,
        string rightName,
        string? leftName = null,
        string? title = null,
        ChartKind kind = ChartKind.Line) =>
        ChartExtensions.ChartSecondary(source, x, y, yRight, rightName, leftName, title, kind);

    /// <summary>基准测试：跑 <paramref name="iterations"/> 次并返回平均耗时。</summary>
    public static BenchmarkResult Benchmark(Action action, int iterations = 1000) =>
        BenchmarkRunner.Run("benchmark", action, iterations);

    /// <summary>带标题的基准测试。</summary>
    public static BenchmarkResult Benchmark(string name, Action action, int iterations = 1000) =>
        BenchmarkRunner.Run(name, action, iterations);

    /// <inheritdoc cref="Benchmark(Action, int)"/>
    public static BenchmarkResult Benchmark<T>(Func<T> func, int iterations = 1000) =>
        BenchmarkRunner.Run("benchmark", func, iterations);

    /// <inheritdoc cref="Benchmark(string, Action, int)"/>
    public static BenchmarkResult Benchmark<T>(string name, Func<T> func, int iterations = 1000) =>
        BenchmarkRunner.Run(name, func, iterations);

    /// <summary>运行当前查询里的 xUnit 测试（[Fact]/[Theory]），结果写进结果区。</summary>
    public static void RunTests() => BenchmarkRunner.RunTests();

    /// <summary>
    /// 执行一条 shell 命令，输出（标准输出 + 标准错误）写到结果区，返回标准输出的每一行。
    /// </summary>
    /// <example>
    /// <code>
    /// Util.Cmd ("git log --oneline -5");
    /// </code>
    /// </example>
    /// <remarks>
    /// 与参考实现同口径：命令输出直接可见，返回值只含标准输出
    /// （所以「只有错误输出的命令」返回空集合是正常的）。
    /// <para>
    /// ponytail: 不设命令超时。取消查询会结束整个宿主进程，等价于强杀；
    /// 若以后要支持「不杀宿主也能取消长命令」，这里得加 CancellationToken 与 Kill(entireProcessTree)。
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> Cmd(
        string command,
        string? workingDirectory = null,
        [CallerLineNumber] int sourceLine = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        var isWindows = OperatingSystem.IsWindows();
        var startInfo = new ProcessStartInfo(isWindows ? "cmd.exe" : "/bin/sh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
        };
        startInfo.ArgumentList.Add(isWindows ? "/c" : "-c");
        startInfo.ArgumentList.Add(command);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动命令进程。");

        // 两个流必须同时读：只读一个时另一路写满管道缓冲区，进程会卡在写、WaitForExit 永远不返回。
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();

        var merged = (stderr.Length > 0 ? stdout + Environment.NewLine + stderr : stdout)
            .TrimEnd('\r', '\n');
        if (merged.Length > 0)
        {
            ResultsWriter.Current?.WriteText(merged, "Cmd", sourceLine > 0 ? sourceLine : null);
        }

        return stdout.Length == 0
            ? []
            : stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd('\r'))
                .ToArray();
    }

    /// <summary>把一段 HTML 原样写进结果区（参考实现的 <c>Util.RawHtml</c>）。</summary>
    /// <remarks>
    /// 信任边界与查询代码相同：标记由脚本作者提供，不转义、不净化。
    /// 返回 <c>void</c>：表达式模式会自动 Dump 返回值，若返回字符串会再印一遍转义后的原文。
    /// </remarks>
    public static void RawHtml(string html, string? title = null, [CallerLineNumber] int sourceLine = 0) =>
        ResultsWriter.Current?.WriteHtml(html, title, sourceLine > 0 ? sourceLine : null);

    /// <summary>用系统默认浏览器打开一个 http/https 链接。</summary>
    /// <remarks>
    /// 只放行 http/https：<c>UseShellExecute</c> 会交给系统协议处理器，
    /// 放任 <c>file:</c>/<c>ms-*:</c> 之类的 scheme 等于让脚本随手拉起本机程序。
    /// </remarks>
    public static void OpenUrl(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("只允许打开 http/https 链接。", nameof(url));
        }

        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    /// <summary>把若干值横向排成一行输出（参考实现的 <c>Util.HorizontalRun</c>）。</summary>
    /// <param name="withGaps">是否在元素之间留间距；参考实现里竖排无间距，横排可带标题。</param>
    /// <remarks>
    /// 返回 <c>void</c>，理由同 <see cref="RawHtml"/>：表达式模式会把返回值再 Dump 一遍。
    /// <para>
    /// 元素没有行号：「params 必须放最后」与 <c>[CallerLineNumber]</c> 冲突，
    /// 「从编辑器滚动结果」对这类输出只能靠前一个已知行号块定位。
    /// </para>
    /// </remarks>
    public static void HorizontalRun(bool withGaps, params object?[] elements) =>
        WriteRun("lp-hrun", withGaps ? 16 : 0, elements);

    /// <summary>横向排列，元素之间不留间距。</summary>
    public static void HorizontalRun(params object?[] elements) => WriteRun("lp-hrun", 0, elements);

    /// <summary>把若干值纵向排列输出（参考实现的 <c>Util.VerticalRun</c>）。</summary>
    public static void VerticalRun(params object?[] elements) => WriteRun("lp-vrun", 0, elements);

    /// <summary>输出一张图片（参考实现的 <c>Util.Image</c>，支持 PNG / JPEG / GIF / BMP / WebP 字节）。</summary>
    /// <remarks>
    /// 图片以 data URI 内嵌进 HTML 块：WPF 端 WebView 直接显示，Arc 端由 <c>HtmlDumpParser</c> 还原成原生图片块。
    /// 不走临时文件 —— 结果 HTML 可能被导出，临时文件路径一失效图就没了。
    /// <para>
    /// 体积上限见 <see cref="ImagePayload.MaxBytes"/>：base64 会让载荷增大约 1/3，而同一份结果
    /// 会同时存在于结果块、跨进程载荷与 WebView 文档里，不设上限等于把三份副本叠起来赌内存。
    /// 超限时不抛异常，只写一行「图片过大」——脚本不该因为配图太大而整段失败。
    /// </para>
    /// </remarks>
    public static void Image(byte[] imageData, [CallerLineNumber] int sourceLine = 0) =>
        WriteImage(imageData, sourceLine);

    /// <summary>从本地路径或 <c>file:</c> URI 读一张图片输出。</summary>
    /// <remarks>不支持 http 远程地址：出网只允许 AI 与 NuGet 两类请求。</remarks>
    public static void Image(string pathOrUri, [CallerLineNumber] int sourceLine = 0) =>
        WriteImageOrReport(pathOrUri, sourceLine);

    /// <summary>从 <c>file:</c> URI 读一张图片输出；其它 scheme 直接拒绝。</summary>
    public static void Image(Uri uri, [CallerLineNumber] int sourceLine = 0)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsFile)
        {
            throw new ArgumentException("只支持本地文件（file: URI）：脚本不允许把远程地址当图片源。", nameof(uri));
        }

        WriteImageOrReport(uri.LocalPath, sourceLine);
    }

    /// <summary>按路径输出图片：先看文件长度，超限时只写一行说明（不把几百 MB 读进内存再拒绝）。</summary>
    private static void WriteImageOrReport(string pathOrUri, int sourceLine)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pathOrUri);
        var path = ResolveLocalPath(pathOrUri);

        var length = new FileInfo(path).Length;
        if (length > ImagePayload.MaxBytes)
        {
            ResultsWriter.Current?.WriteText(
                ImagePayload.DescribeLimit(length),
                sourceLine: sourceLine > 0 ? sourceLine : null);
            return;
        }

        WriteImage(File.ReadAllBytes(path), sourceLine);
    }

    private static string ResolveLocalPath(string pathOrUri)
    {
        if (File.Exists(pathOrUri))
        {
            return pathOrUri;
        }

        if (Uri.TryCreate(pathOrUri, UriKind.Absolute, out var uri) && uri.IsFile && File.Exists(uri.LocalPath))
        {
            return uri.LocalPath;
        }

        throw new FileNotFoundException(
            "找不到图片文件；只支持本地路径或 file: URI（远程地址不在允许的出网范围内）。",
            pathOrUri);
    }

    private static void WriteRun(string cssClass, int gap, object?[] elements)
    {
        if (elements.Length == 0 || ResultsWriter.Current is not { } writer)
        {
            return;
        }

        var html = new StringBuilder("<div class=\"").Append(cssClass).Append('"');
        if (cssClass == "lp-hrun")
        {
            // 布局写在内联样式里：导出 HTML 时没有结果区的样式表，靠类名排版会塌成一列。
            html.Append(" style=\"display:flex;align-items:flex-start;flex-wrap:wrap");
            if (gap > 0)
            {
                html.Append(";gap:").Append(gap).Append("px");
            }

            html.Append('"');
        }

        html.Append('>');
        foreach (var element in elements)
        {
            html.Append("<div class=\"lp-run-item\">")
                .Append(writer.FormatValue(element))
                .Append("</div>");
        }

        html.Append("</div>");
        writer.WriteHtml(html.ToString());
    }

    private static void WriteImage(byte[] imageData, int sourceLine)
    {
        ArgumentNullException.ThrowIfNull(imageData);
        if (imageData.Length == 0)
        {
            throw new ArgumentException("图片数据为空。", nameof(imageData));
        }

        // 超限时降级成一行文字：宁可告诉用户「太大了」，也不要让三份副本一起去赌内存。
        if (imageData.Length > ImagePayload.MaxBytes)
        {
            ResultsWriter.Current?.WriteText(
                ImagePayload.DescribeLimit(imageData.Length),
                sourceLine: sourceLine > 0 ? sourceLine : null);
            return;
        }

        var mime = SniffImageMime(imageData)
            ?? throw new ArgumentException("无法识别的图片格式（支持 PNG / JPEG / GIF / BMP / WebP）。", nameof(imageData));

        var html = new StringBuilder("<div class=\"lp-image\"><img alt=\"image\" style=\"max-width:100%;height:auto\" src=\"data:")
            .Append(mime)
            .Append(";base64,")
            .Append(Convert.ToBase64String(imageData))
            .Append("\" /></div>");
        ResultsWriter.Current?.WriteHtml(html.ToString(), sourceLine: sourceLine > 0 ? sourceLine : null);
    }

    /// <summary>按文件头判断图片类型：宁可拒绝，也不要让浏览器对着乱码画一个裂图。</summary>
    private static string? SniffImageMime(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]))
        {
            return "image/png";
        }

        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        if (data.StartsWith("GIF8"u8))
        {
            return "image/gif";
        }

        if (data.StartsWith("BM"u8))
        {
            return "image/bmp";
        }

        if (data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        return null;
    }
}
