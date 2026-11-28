using System.Globalization;
using System.Net;
using System.Text;

namespace LinqCode.Core.Charts;

/// <summary>导出格式。两种格式共用同一套命名/尺寸/配色，只有落笔与编码方式不同。</summary>
public enum ChartExportFormat
{
    /// <summary>矢量：XML 文档，可缩放、可再编辑，浏览器/Office 都能直接打开。</summary>
    Svg,

    /// <summary>位图：任何不认 SVG 的地方（聊天窗、邮件、PPT 老版本）都能贴。</summary>
    Png,
}

/// <summary>
/// 把 <see cref="ChartSpec"/> 导出成可以单独打开的 SVG / PNG 文件。
/// </summary>
/// <remarks>
/// 为什么要单独一个类，而不是让两端各自包一层：
/// <b>导出物的字节必须一样</b>。用户在 WPF 里导出的图和 Arc 里导出的图，如果只差一个
/// XML 声明、一个 BOM 或者一处转义，就会出现「同一张图在两个前端里，一个能被 Office 打开、
/// 另一个报格式错误」这种没人能复现的 bug。所以文档头、元数据、编码全部只在这里产生。
/// <para>
/// 与 <see cref="ChartSvg.Render"/> 的关系是「包一层」：图元仍由它画（两端在界面里看到的
/// 就是同一份布局），这里只补文档外壳 —— XML 声明、<c>&lt;title&gt;</c>/<c>&lt;desc&gt;</c> 元数据。
/// </para>
/// </remarks>
public static class ChartExport
{
    /// <summary>导出默认宽度（px）。与结果面板里图表的常见显示宽度接近。</summary>
    public const double DefaultWidth = 720;

    /// <summary>导出默认高度（px）。4:3 附近，图例与横轴标签都放得下。</summary>
    public const double DefaultHeight = 420;

    /// <summary>导出文件的扩展名（小写，不带点）。</summary>
    public const string Extension = "svg";

    /// <summary>位图导出的扩展名。命名规则与 SVG 共用，只有扩展名与写入方式不同。</summary>
    public const string PngExtension = "png";

    /// <summary>按格式取扩展名（不带点）。</summary>
    public static string ExtensionOf(ChartExportFormat format) =>
        format == ChartExportFormat.Png ? PngExtension : Extension;

    /// <summary>
    /// 导出用的字体栈。SVG 的 <c>font-family</c> 与两端 PNG 的光栅化共用这一个串。
    /// </summary>
    /// <remarks>
    /// 不取界面主题字体：同一个脚本在 WPF 与 Arc 里导出的图，字形必须一样，
    /// 否则「图例换行位置不同」会被当成数据问题排查。末尾一定要带 <c>sans-serif</c> 兜底，
    /// Arc 还要能跑在没装 Segoe UI / 微软雅黑的机器上。
    /// </remarks>
    public const string FontStack = "Segoe UI, Microsoft YaHei, sans-serif";

    /// <summary>导出用的前景色（文字与网格线）：深浅两套，与配色表同一批定下来。</summary>
    public static string ForegroundFor(bool dark) => dark ? "#D4D4D4" : "#1F1F1F";

    /// <summary>导出用的底色。深色底不是纯黑：纯黑贴进文档会像一块洞。</summary>
    public static string BackgroundFor(bool dark) => dark ? "#1E1E1E" : "#FFFFFF";

    /// <summary>
    /// 按导出配色把一张图画到任意设备上。
    /// </summary>
    /// <remarks>
    /// 两端导出 PNG 必须走这一句，而不是各自 <c>ChartPainter.Paint(canvas, spec, 自己的配色)</c>：
    /// 各写一遍配色，迟早在深色主题下导出一张浅底图、或者两端底色差一个色阶。
    /// </remarks>
    /// <remarks>
    /// 导出<b>不带交互状态</b>：文件要能复现，用户点图例藏了一条线再导出，
    /// 下个月打开这张图不会记得「为什么少一条」。隐藏与缩放只属于屏幕上这一次看。
    /// </remarks>
    public static void Paint(IChartCanvas canvas, ChartSpec? spec, bool dark = false) =>
        ChartPainter.Paint(canvas, spec, ChartPalette.For(dark), ForegroundFor(dark), BackgroundFor(dark));

    /// <summary>
    /// 生成完整 SVG 文档（含 XML 声明），内容与界面里看到的一致。
    /// </summary>
    /// <param name="spec">图表数据；null 或空数据会得到一张带提示的空图，而不是抛异常。</param>
    /// <param name="dark">true 用深色配色（深底浅字），false 用浅色配色。</param>
    public static string BuildSvgDocument(
        ChartSpec? spec,
        bool dark = false,
        double width = DefaultWidth,
        double height = DefaultHeight)
    {
        var normalized = ChartSpec.Normalize(spec);
        var foreground = ForegroundFor(dark);
        var background = BackgroundFor(dark);

        var inner = ChartSvg.Render(
            normalized,
            Math.Max(width, 120),
            Math.Max(height, 90),
            ChartPalette.For(dark),
            foreground,
            background);

        // 第一个 '>' 一定结束 <svg ...> 开标签：Render 的第一段就是它，且属性值里不含 '>'。
        var openEnd = inner.IndexOf('>', StringComparison.Ordinal);
        var builder = new StringBuilder(inner.Length + 256);
        builder.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\"?>\n");

        if (openEnd < 0)
        {
            // 理论上不会发生；真发生了也要产出可打开的文件，而不是把半截字符串写到磁盘上。
            builder.Append(inner);
            return builder.ToString();
        }

        builder.Append(inner.AsSpan(0, openEnd + 1));

        // <title> 既是浏览器标签页/工具提示的来源，也是无障碍读屏唯一能拿到的图名。
        // 用标题而不是种类名：导出文件名和图内元数据应该能对上。
        var title = string.IsNullOrWhiteSpace(normalized.Title)
            ? KindName(normalized.Kind)
            : normalized.Title!.Trim();
        builder.Append("<title>").Append(Esc(title)).Append("</title>");
        builder.Append("<desc>")
            .Append(Esc(string.Create(
                CultureInfo.InvariantCulture,
                $"{KindName(normalized.Kind)}；{normalized.Series.Count} 个系列，{normalized.Categories.Count} 个分类。")))
            .Append("</desc>");
        builder.Append(inner.AsSpan(openEnd + 1));
        return builder.ToString();
    }

    /// <summary>
    /// 把 SVG 写到磁盘。UTF-8 <b>不带 BOM</b>：带 BOM 的文件在部分查看器里会把 BOM 当内容、
    /// 在图前多出一个方块，而 SVG 规范本身允许省略 BOM。
    /// </summary>
    /// <returns>写入的字节数，便于调用方在状态栏里报一句。</returns>
    public static int WriteSvg(
        string path,
        ChartSpec? spec,
        bool dark = false,
        double width = DefaultWidth,
        double height = DefaultHeight)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var document = BuildSvgDocument(spec, dark, width, height);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(path, document, encoding);
        return encoding.GetByteCount(document);
    }

    /// <summary>
    /// 建议文件名：<c>标题-20261125-231500-01.svg</c>。
    /// </summary>
    /// <remarks>
    /// 导多张图时序号必须补零：文件管理器按名称排序，<c>-10</c> 会排到 <c>-2</c> 前面，
    /// 用户按顺序贴进文档时就会错位。
    /// </remarks>
    public static string SuggestFileName(
        ChartSpec? spec,
        DateTimeOffset at,
        int index = 1,
        int total = 1,
        string extension = Extension)
    {
        var normalized = ChartSpec.Normalize(spec);
        var title = string.IsNullOrWhiteSpace(normalized.Title) ? KindName(normalized.Kind) : normalized.Title!.Trim();
        var slug = Slug(title);
        var stamp = at.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return total <= 1
            ? $"{slug}-{stamp}.{extension}"
            : $"{slug}-{stamp}-{index.ToString("00", CultureInfo.InvariantCulture)}.{extension}";
    }

    /// <summary>
    /// 展开实际要写的文件路径：单张写 <paramref name="targetPath"/>，多张在它旁边按序号展开。
    /// </summary>
    /// <remarks>
    /// 拆文件名的规则放在内核而不是各前端：两个前端各写一遍「多张时怎么补序号」，
    /// 迟早一个用 <c>-1</c>、一个用 <c>(1)</c>，用户看到的导出结果就不一样了。
    /// PNG 与 SVG 也共用这一套，于是「一次导出三张图」在两个格式下文件名完全对齐。
    /// </remarks>
    public static IReadOnlyList<string> ExpandTargets(int count, string targetPath, string extension = Extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        if (count <= 0)
        {
            return [];
        }

        if (count == 1)
        {
            return [targetPath];
        }

        var directory = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrEmpty(directory))
        {
            directory = Environment.CurrentDirectory;
        }

        var stem = Path.GetFileNameWithoutExtension(targetPath);
        var paths = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            // 序号补零：文件管理器按名称排序，-10 会排到 -2 前面。
            paths.Add(Path.Combine(
                directory,
                string.Create(CultureInfo.InvariantCulture, $"{stem}-{i + 1:00}.{extension}")));
        }

        return paths;
    }

    /// <summary>
    /// 一次导出多张图：单张写 <paramref name="targetPath"/>，多张在它旁边按序号展开。
    /// </summary>
    /// <returns>实际写出的文件路径（按图在结果里的出现顺序）。</returns>
    /// <remarks>
    /// 拆文件名的规则放在内核而不是各前端：两个前端各写一遍「多张时怎么补序号」，
    /// 迟早一个用 <c>-1</c>、一个用 <c>(1)</c>，用户看到的导出结果就不一样了。
    /// </remarks>
    public static IReadOnlyList<string> WriteAll(
        IReadOnlyList<ChartSpec?> specs,
        string targetPath,
        bool dark = false,
        double width = DefaultWidth,
        double height = DefaultHeight)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        var paths = ExpandTargets(specs.Count, targetPath);
        for (var i = 0; i < paths.Count; i++)
        {
            WriteSvg(paths[i], specs[i], dark, width, height);
        }

        return paths;
    }

    /// <summary>图表种类的中文名（图内元数据与默认文件名共用）。</summary>
    public static string KindName(ChartKind kind) => kind switch
    {
        ChartKind.Line => "折线图",
        ChartKind.Bar => "柱状图",
        ChartKind.Pie => "饼图",
        ChartKind.Area => "面积图",
        ChartKind.Scatter => "散点图",
        ChartKind.Radar => "雷达图",
        ChartKind.Funnel => "漏斗图",
        _ => "图表",
    };

    /// <summary>文件名净化：去掉路径分隔符与 Windows 非法字符，连续空白折成一个连字符。</summary>
    private static string Slug(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(title.Length);
        var lastWasSeparator = false;
        foreach (var c in title)
        {
            var isSeparator = char.IsWhiteSpace(c) || c is '-' or '_' or '·';
            if (isSeparator)
            {
                if (!lastWasSeparator && builder.Length > 0)
                {
                    builder.Append('-');
                }

                lastWasSeparator = true;
                continue;
            }

            if (Array.IndexOf(invalid, c) >= 0 || c is ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                continue;
            }

            builder.Append(c);
            lastWasSeparator = false;
        }

        var slug = builder.ToString().Trim('-', '.');
        if (slug.Length > 60)
        {
            slug = slug[..60].TrimEnd('-', '.');
        }

        return slug.Length == 0 ? "chart" : slug;
    }

    /// <summary>文本节点转义。与 ChartSvg 内部同一套做法，但这里只需要处理元素内容。</summary>
    private static string Esc(string text) => WebUtility.HtmlEncode(text);
}
