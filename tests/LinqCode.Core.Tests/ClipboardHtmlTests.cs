using System.Globalization;
using System.Text;
using LinqCode.Core.Results;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>CF_HTML 的四个偏移必须按 UTF-8 字节算，否则中文结果贴进 Word 会被截断。</summary>
public sealed class ClipboardHtmlTests
{
    [Fact]
    public void OffsetsPointAtTheFragmentInUtf8Bytes()
    {
        const string fragment = "<p>中文 结果</p>";
        var bytes = Encoding.UTF8.GetBytes(ClipboardHtml.WrapCfHtml(fragment));

        var start = ReadOffset("StartFragment:");
        var end = ReadOffset("EndFragment:");

        Assert.Equal("<!--StartFragment-->", Encoding.UTF8.GetString(bytes, start - 20, 20));
        Assert.Equal(fragment, Encoding.UTF8.GetString(bytes, start, end - start));
        Assert.Equal("<!--EndFragment-->", Encoding.UTF8.GetString(bytes, end, 18));

        int ReadOffset(string key)
        {
            var text = Encoding.UTF8.GetString(bytes);
            var at = text.IndexOf(key, StringComparison.Ordinal) + key.Length;
            return int.Parse(text.AsSpan(at, 10), CultureInfo.InvariantCulture);
        }
    }
}
