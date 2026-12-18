using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;

namespace LINQPad;

public static partial class Util
{
    // 图片：路径/URI/字节三条入口 → 读盘或直出 → 嗅探 MIME → 落成结果节点。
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
        ResultsWriter.Current?.WriteHtml(
            html.ToString(),
            sourceLine: sourceLine > 0 ? sourceLine : null,
            plainText: "[图片]");
    }

    /// <summary>按文件头判断图片类型：宁可拒绝，也不要让浏览器对着乱码画一个裂图。</summary>
    internal static string? SniffImageMime(ReadOnlySpan<byte> data)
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
