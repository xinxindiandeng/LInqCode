using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic;

internal static partial class SymbolText
{
    // XML 文档注释：摘要、param 文档、按符号找文档文件。注释里的多行缩进要拍平。
    /// <summary>取 XML 文档注释里的 <c>&lt;summary&gt;</c>，压成单行。</summary>
    public static string? ExtractSummary(ISymbol symbol)
    {
        var root = LoadDocumentation(symbol);
        return root?.Element("summary") is { } summary ? Flatten(summary.Value) : null;
    }

    /// <summary>
    /// 取 <c>&lt;param name="x"&gt;</c> 的说明，按形参名索引。
    /// </summary>
    /// <remarks>
    /// 形参自己的 <see cref="ISymbol.GetDocumentationCommentXml"/> 是空的——注释写在**方法**上，
    /// 所以必须解析方法的 XML 再按 name 匹配。一次解析返回整张表，避免每个形参各解析一遍。
    /// </remarks>
    public static IReadOnlyDictionary<string, string> ExtractParameterDocs(ISymbol symbol)
    {
        var root = LoadDocumentation(symbol);
        if (root is null)
        {
            return EmptyParameters;
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var parameter in root.Elements("param"))
        {
            var name = parameter.Attribute("name")?.Value;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (Flatten(parameter.Value) is { } text)
            {
                result[name] = text;
            }
        }

        return result;
    }

    private static readonly IReadOnlyDictionary<string, string> EmptyParameters =
        new Dictionary<string, string>(0);

    private static XElement? LoadDocumentation(ISymbol symbol)
    {
        string? xml;
        try
        {
            xml = symbol.GetDocumentationCommentXml();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // 引用程序集的 xml 可能被占用/损坏；悬停不该因为读不到注释就整个失败。
            return null;
        }

        if (string.IsNullOrWhiteSpace(xml))
        {
            return null;
        }

        try
        {
            return XElement.Parse(xml);
        }
        catch (XmlException)
        {
            // 注释没写完（比如正在敲 `<summary>…`）时 XML 就是坏的，当作没有注释。
            return null;
        }
    }

    /// <summary>把多行注释压成单行，并去掉 XML 折叠留下的多余空白。</summary>
    private static string? Flatten(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
