using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

/// <summary>纯文本降级格式。WebView2 不可用时使用。</summary>
public sealed partial class TextResultsFormatter : IResultsFormatter
{
    public string Format(ObjectNode node, FormatOptions options)
    {
        ArgumentNullException.ThrowIfNull(node);
        var builder = new StringBuilder();
        Write(node, options, builder, depth: 0, isRoot: true);
        return builder.ToString();
    }

    private static void Write(ObjectNode node, FormatOptions options, StringBuilder builder, int depth, bool isRoot)
    {
        if (depth > options.MaxDepth)
        {
            builder.Append('…');
            return;
        }

        switch (node)
        {
            case HtmlNode html:
                // 纯文本降级：用内容自己的文本形态，而不是把标签当字符串打出来。
                builder.Append(html.PlainText);
                return;
            case ScalarNode scalar:
                WriteScalar(scalar, builder, isRoot);
                return;
            case ListNode list:
                WriteList(list, options, builder, depth);
                return;
            case ObjectNode obj:
                WriteObject(obj, options, builder, depth);
                return;
        }
    }
}
