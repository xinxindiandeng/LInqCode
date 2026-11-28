using System.Text.RegularExpressions;
using System.Xml;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace LinqCode.Arc.Editor;

/// <summary>
/// 编辑器的 C# 着色：加载自带的 xshd，按主题把命名颜色换成对应色值。
/// </summary>
/// <remarks>
/// 【为什么不用内置定义】AvaloniaEdit 内置的 C# 定义把颜色写死（关键字纯蓝 <c>#0000FF</c>），
/// 深色主题下关键字落在 <c>#1E1E1E</c> 上几乎读不出来——上面那张深色截图就是这个症状。
/// <para>
/// 【怎么改】xshd 里只有名字没有主题语义，AvaloniaEdit 的 <c>HighlightingColor</c> 又不方便整体重写，
/// 于是在加载前把 <c>foreground</c> 的值替换成当前主题的色值，再交给 <c>HighlightingLoader</c>。
/// 换主题时重新加载一份，而不是原地改色：一份定义只被一个编辑器使用，重建的成本远低于排查"改了没刷新"。
/// </para>
/// </remarks>
internal static partial class EditorHighlighting
{
    private const string ResourceName = "LinqCode.Arc.Editor.CSharp.xshd";

    /// <summary>xshd 里的颜色名 → 浅色 / 深色色值（与 WPF 版同一套调色）。</summary>
    private static readonly (string Name, string Light, string Dark)[] Palette =
    [
        ("EditorComment", "#FF008000", "#FF6A9955"),
        ("EditorString", "#FFA31515", "#FFCE9178"),
        ("EditorNumber", "#FF098658", "#FFB5CEA8"),
        ("EditorKeyword", "#FF0000FF", "#FF569CD6"),
        ("EditorControlKeyword", "#FF8F08C4", "#FFC586C0"),
        ("EditorTypeKeyword", "#FF0000FF", "#FF569CD6"),
        ("EditorLiteral", "#FF0000FF", "#FF569CD6"),
        ("EditorPreprocessor", "#FF808080", "#FF9B9B9B"),
        ("EditorTypeName", "#FF2B91AF", "#FF4EC9B0"),
        ("EditorMethod", "#FF74531F", "#FFDCDCAA"),
    ];

    /// <summary>按主题加载一份定义；资源缺失时退回内置定义（宁可难看，也不要没有高亮）。</summary>
    public static IHighlightingDefinition Create(bool dark)
    {
        var assembly = typeof(EditorHighlighting).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            return HighlightingManager.Instance.GetDefinition("C#")
                ?? HighlightingManager.Instance.GetDefinitionByExtension(".cs");
        }

        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        foreach (var (name, light, darkValue) in Palette)
        {
            text = ReplaceColor(text, name, dark ? darkValue : light);
        }

        using var xml = XmlReader.Create(new StringReader(text));
        return HighlightingLoader.Load(xml, HighlightingManager.Instance);
    }

    /// <summary>只改这一条 <c>&lt;Color&gt;</c> 的 foreground，其余属性（斜体等）保持原样。</summary>
    private static string ReplaceColor(string xshd, string name, string foreground) =>
        Regex.Replace(
            xshd,
            $"(<Color\\s+name=\"{Regex.Escape(name)}\"\\s+foreground=\")#[0-9A-Fa-f]{{6,8}}(\")",
            $"$1{foreground}$2");
}
