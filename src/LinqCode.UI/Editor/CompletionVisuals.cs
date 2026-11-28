using System.Windows;
using System.Windows.Media;

namespace LinqCode.UI.Editor;

/// <summary>补全列表的分类图标与配色（借鉴 VS Code / dnSpy：单字母方块比小图片更容易在缩放时保持清晰）。</summary>
internal static class CompletionVisuals
{
    public static string GlyphFor(string kind) => kind switch
    {
        "Class" or "Type" => "C",
        "Interface" => "I",
        "Struct" => "S",
        "Enum" => "E",
        "Delegate" => "D",
        "Method" or "Constructor" or "LocalFunction" => "M",
        "Property" => "P",
        "Field" or "EnumMember" => "F",
        "Event" => "V",
        "Local" => "L",
        "Parameter" => "A",
        "TypeParameter" => "T",
        "Namespace" => "N",
        "Keyword" => "K",
        "Snippet" => "\u00BB",
        _ => "·",
    };

    public static Brush BrushFor(string kind, string source) =>
        Resolve(GlyphBrushKeyFor(kind, source));

    /// <summary>分类 → 图标底色键；让调用方能在别的资源域里解析同一套配色（离屏渲染验收）。</summary>
    public static string GlyphBrushKeyFor(string kind, string source)
    {
        if (string.Equals(source, "Snippet", StringComparison.Ordinal))
        {
            return "CompletionGlyphSnippetBrush";
        }

        return kind switch
        {
            "Namespace" => "CompletionGlyphNamespaceBrush",
            "Keyword" => "CompletionGlyphKeywordBrush",
            "Method" or "Constructor" or "LocalFunction" => "CompletionGlyphMethodBrush",
            "Class" or "Type" or "Interface" or "Struct" or "Enum" or "Delegate" or "TypeParameter"
                => "CompletionGlyphTypeBrush",
            _ => "CompletionGlyphMemberBrush",
        };
    }

    public static Brush Resolve(string key, Brush? fallback = null) =>
        Application.Current?.TryFindResource(key) as Brush ?? fallback ?? Brushes.Gray;

    /// <summary>说明面板里的分类中文标签；未知分类原样返回。</summary>
    public static string KindLabel(string kind) => kind switch
    {
        "Class" => "类",
        "Interface" => "接口",
        "Struct" => "结构",
        "Enum" => "枚举",
        "Delegate" => "委托",
        "Method" => "方法",
        "Constructor" => "构造函数",
        "LocalFunction" => "本地函数",
        "Property" => "属性",
        "Field" => "字段",
        "EnumMember" => "枚举成员",
        "Event" => "事件",
        "Local" => "局部变量",
        "Parameter" => "参数",
        "TypeParameter" => "类型参数",
        "Namespace" => "命名空间",
        "Keyword" => "关键字",
        "Snippet" => "片段",
        _ => kind,
    };
}
