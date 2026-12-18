using System.Windows;
using System.Windows.Media;
using LinqCode.Localization;
using LinqCode.UI.Localization;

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

    /// <summary>说明面板里的分类标签；未知分类原样返回。</summary>
    public static string KindLabel(string kind, ILocalizer? localizer = null)
    {
        var (key, fallback) = kind switch
        {
            "Class" => ("Completion.Kind.Class", "类"),
            "Interface" => ("Completion.Kind.Interface", "接口"),
            "Struct" => ("Completion.Kind.Struct", "结构"),
            "Enum" => ("Completion.Kind.Enum", "枚举"),
            "Delegate" => ("Completion.Kind.Delegate", "委托"),
            "Method" => ("Completion.Kind.Method", "方法"),
            "Constructor" => ("Completion.Kind.Constructor", "构造函数"),
            "LocalFunction" => ("Completion.Kind.LocalFunction", "本地函数"),
            "Property" => ("Completion.Kind.Property", "属性"),
            "Field" => ("Completion.Kind.Field", "字段"),
            "EnumMember" => ("Completion.Kind.EnumMember", "枚举成员"),
            "Event" => ("Completion.Kind.Event", "事件"),
            "Local" => ("Completion.Kind.Local", "局部变量"),
            "Parameter" => ("Completion.Kind.Parameter", "参数"),
            "TypeParameter" => ("Completion.Kind.TypeParameter", "类型参数"),
            "Namespace" => ("Completion.Kind.Namespace", "命名空间"),
            "Keyword" => ("Completion.Kind.Keyword", "关键字"),
            "Snippet" => ("Completion.Kind.Snippet", "片段"),
            _ => (string.Empty, kind),
        };

        return key.Length == 0 ? fallback : (localizer ?? LocalizationHub.Current)?[key] ?? fallback;
    }
}
