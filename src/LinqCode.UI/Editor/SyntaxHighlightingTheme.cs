using System.Windows;
using System.Windows.Media;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace LinqCode.UI.Editor;

/// <summary>
/// 编辑器的 C# 着色定义：加载自带的 <c>CSharp.xshd</c>，按当前主题把命名颜色换成主题画刷。
/// </summary>
/// <remarks>
/// 【为什么要自建】AvalonEdit 内置的 CSharp-Mode 把颜色写死在 xshd 里，改不了。
/// 深色主题下关键字仍是纯蓝 <c>#0000FF</c>，落在 <c>#1E1E1E</c> 背景上几乎读不出来。
/// <para>
/// 【关键取舍】xshd 里的颜色只声明"名字"，色值由主题资源注入。
/// 这样一份定义能同时服务浅/深两套主题，切换主题时不必重新加载定义——
/// 只需改写 <see cref="HighlightingColor.Foreground"/> 再重绘文字行（开销远低于重建 highlighter）。
/// </para>
/// <para>
/// 每个编辑器实例各自持有一份定义（<see cref="Create"/> 每次新加载），
/// 避免多标签页共享同一个 <see cref="HighlightingColor"/> 实例时互相改色。
/// </para>
/// </remarks>
internal static class SyntaxHighlightingTheme
{
    private const string ResourceName = "LinqCode.UI.Editor.CSharp.xshd";

    /// <summary>xshd 里的颜色名 → 主题画刷键。</summary>
    private static readonly (string ColorName, string BrushKey)[] Palette =
    [
        ("EditorComment", "EditorCommentBrush"),
        ("EditorString", "EditorStringBrush"),
        ("EditorNumber", "EditorNumberBrush"),
        ("EditorKeyword", "EditorKeywordBrush"),
        ("EditorControlKeyword", "EditorControlKeywordBrush"),
        ("EditorTypeKeyword", "EditorTypeKeywordBrush"),
        ("EditorLiteral", "EditorLiteralBrush"),
        ("EditorPreprocessor", "EditorPreprocessorBrush"),
        ("EditorTypeName", "EditorTypeNameBrush"),
        ("EditorMethod", "EditorMethodBrush"),
    ];

    /// <summary>加载一份新的着色定义；资源缺失时退回 AvalonEdit 内置定义（宁可难看，也不要没有高亮）。</summary>
    public static IHighlightingDefinition Create()
    {
        var assembly = typeof(SyntaxHighlightingTheme).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            return HighlightingManager.Instance.GetDefinition("C#")
                ?? HighlightingManager.Instance.GetDefinitionByExtension(".cs");
        }

        using var reader = XmlReader.Create(stream);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    /// <summary>把主题色写进定义的命名颜色；找不到某个画刷或颜色时跳过该项，不影响其余着色。</summary>
    public static void Apply(IHighlightingDefinition definition, FrameworkElement host)
    {
        foreach (var (colorName, brushKey) in Palette)
        {
            if (definition.GetNamedColor(colorName) is not { } color)
            {
                continue;
            }

            if (host.TryFindResource(brushKey) is not SolidColorBrush brush)
            {
                continue;
            }

            color.Foreground = new SimpleHighlightingBrush(brush.Color);
        }
    }
}
