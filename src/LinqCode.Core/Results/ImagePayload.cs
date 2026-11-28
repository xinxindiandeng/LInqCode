using System.Globalization;

namespace LinqCode.Core.Results;

/// <summary>
/// 图片结果的体积预算。两端（写入侧与解析侧）共用同一份上限，避免出现
/// 「脚本愿意发、界面不愿意收」的错位。
/// </summary>
/// <remarks>
/// 【为什么要上限】图片走 data URI 内嵌在结果 HTML 里：base64 会让载荷膨胀约 1/3，
/// 而结果 HTML 会同时存在于「结果块字符串」「跨进程载荷」「WebView 文档」三处。
/// 一张 200 MB 的位图能把这几个副本叠加成 1 GB 级别的常驻内存 ——
/// 用户看到的是「导出个图片结果，程序没了」。所以超过上限时降级成一行文字，
/// 把「为什么没图」说清楚，而不是让进程去赌内存。
/// </remarks>
public static class ImagePayload
{
    /// <summary>单张图片的字节上限（解码后）。32 MB 足够放下 4K 级 PNG 截图。</summary>
    public const int MaxBytes = 32 * 1024 * 1024;

    /// <summary>base64 文本长度 → 解码后字节数的保守上界（每 4 个字符 3 字节）。</summary>
    /// <param name="base64Length">不含 <c>data:</c> 前缀与逗号的 base64 长度。</param>
    public static long DecodedUpperBound(long base64Length) => base64Length / 4 * 3;

    /// <summary>超限时的说明文字：写进结果区，替代那张放不下的图。</summary>
    public static string DescribeLimit(long bytes) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"[图片过大：{bytes / 1048576.0:F1} MB，上限 {MaxBytes / 1048576} MB]");
}
