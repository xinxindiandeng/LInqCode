using System.Text;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic.Definition;

internal static partial class MetadataDeclarationWriter
{
    // 输出与锚点：缩进写行、锚点登记（锚点 id 与行号绑定）、成员的层级提示。
    private static void AppendLine(StringBuilder builder, int indent, string text)
    {
        builder.Append(' ', indent * 4).AppendLine(text);
    }

    // ---- 可点击片段（锚点） ----

    /// <summary>写一行成员声明，并登记它的可点击区间。</summary>
    /// <remarks>
    /// 起点要在 <see cref="AppendLine"/> **之前**算：缩进是这次追加才写进去的，
    /// 追加后再拿 <c>builder.Length</c> 就已经是行尾了。
    /// </remarks>
    private static void AppendAnchor(
        StringBuilder builder,
        int indent,
        string text,
        ISymbol symbol,
        List<DeclarationAnchor> anchors)
    {
        var start = builder.Length + (indent * 4);
        AppendLine(builder, indent, text);
        AddAnchor(anchors, start, text, symbol, HintOf(symbol));
    }

    /// <summary>登记一个锚点；拿不到文档注释 ID 的符号（极少数合成符号）直接跳过。</summary>
    private static void AddAnchor(
        List<DeclarationAnchor> anchors,
        int start,
        string text,
        ISymbol symbol,
        string hint)
    {
        if (DocumentationCommentId.CreateDeclarationId(symbol.OriginalDefinition) is not { Length: > 0 } id)
        {
            return;
        }

        anchors.Add(new DeclarationAnchor(start, text.Length, id, TitleOf(symbol), hint));
    }

    /// <summary>悬停提示：把"点进去会看到什么"写清楚，比一句泛泛的"点击查看"有用。</summary>
    private static string HintOf(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol nested => $"查看嵌套类型 {nested.Name} 的成员",
        IMethodSymbol method => $"查看 {SignatureOf(method)}",
        IPropertySymbol or IFieldSymbol or IEventSymbol => $"查看 {symbol.Name} 的声明",
        _ => $"查看 {symbol.Name}",
    };
}
