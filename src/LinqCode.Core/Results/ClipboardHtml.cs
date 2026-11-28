using System.Text;

namespace LinqCode.Core.Results;

/// <summary>
/// 把一段 HTML 片段包成 Windows 剪贴板认的 <c>CF_HTML</c> 载荷。
/// </summary>
/// <remarks>
/// 「复制结果到 Word」走的是这条通路：Word 只认带偏移头的 <c>HTML Format</c>，
/// 直接塞裸 HTML 会被当成纯文本贴出来。偏移全是<b>字节</b>偏移（UTF-8），不是字符数 ——
/// 结果里只要有一个中文，按字符算的偏移就会让 Word 少读/多读几个字。
/// <para>
/// 两个前端共用这一份：各写一遍迟早在包头换行符上分叉（CRLF/LF），
/// 表现是「Arc 复制出去能贴、WPF 贴出来丢半张表」这种没人猜得到原因的毛病。
/// </para>
/// </remarks>
public static class ClipboardHtml
{
    private const string HeaderTemplate =
        "Version:1.0\r\n" +
        "StartHTML:{0:0000000000}\r\n" +
        "EndHTML:{1:0000000000}\r\n" +
        "StartFragment:{2:0000000000}\r\n" +
        "EndFragment:{3:0000000000}\r\n";

    private static readonly CompositeFormat HeaderFormat = CompositeFormat.Parse(HeaderTemplate);

    private const string Prefix = "<html><body>\r\n<!--StartFragment-->";
    private const string Suffix = "<!--EndFragment-->\r\n</body></html>";

    /// <summary>把 HTML 片段包成 CF_HTML。片段可以是整页文档，也可以是半截标记。</summary>
    public static string WrapCfHtml(string fragmentHtml)
    {
        ArgumentNullException.ThrowIfNull(fragmentHtml);

        // 包头长度只取决于模板本身：先用全 0 占位量一次，之后四个数字都是 10 位定宽，长度不会变。
        var headerLength = Encoding.UTF8.GetByteCount(string.Format(
            System.Globalization.CultureInfo.InvariantCulture, HeaderFormat, 0, 0, 0, 0));

        var startHtml = headerLength;
        var startFragment = startHtml + Encoding.UTF8.GetByteCount(Prefix);
        var endFragment = startFragment + Encoding.UTF8.GetByteCount(fragmentHtml);
        var endHtml = endFragment + Encoding.UTF8.GetByteCount(Suffix);

        var builder = new StringBuilder(headerLength + endHtml + 32);
        builder.AppendFormat(
            System.Globalization.CultureInfo.InvariantCulture,
            HeaderFormat, startHtml, endHtml, startFragment, endFragment);
        builder.Append(Prefix).Append(fragmentHtml).Append(Suffix);
        return builder.ToString();
    }
}
