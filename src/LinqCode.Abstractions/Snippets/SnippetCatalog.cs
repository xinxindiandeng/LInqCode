namespace LinqCode.Abstractions.Snippets;

/// <summary>
/// 片段目录：内置的「插入」与「包围」两套模板。
/// </summary>
/// <remarks>
/// 模板统一用 <c>\n</c> 换行、每层 4 空格缩进；真正的落盘排版由 <see cref="SnippetText"/> 按当前行缩进重排，
/// 这里只描述相对缩进。快捷键刻意避开关键字（<c>fori</c>/<c>each</c>/<c>cls</c>），
/// 免得补全列表里关键字与同名片段打架。运行时补全与编辑器命令共用这一份，不再各抄一遍。
/// </remarks>
public static class SnippetCatalog
{
    /// <summary>展开后插入符的位置标记。</summary>
    public const char CaretMark = '\u2038';

    /// <summary>包围时被包住的文本的落点标记。</summary>
    public const char SelectionMark = '\u2037';

    /// <summary>插入类片段：在光标处展开。</summary>
    public static IReadOnlyList<CodeSnippet> Inserts { get; } = new[]
    {
        new CodeSnippet("cw", "Console.WriteLine()", "Console.WriteLine(\u2038);"),
        new CodeSnippet("dump", "输出到结果区", "value.Dump(\u2038);"),
        new CodeSnippet("fori", "带下标的 for 循环", "for (var i = 0; i < length; i++)\n{\n    \u2038\n}"),
        new CodeSnippet("each", "遍历集合", "foreach (var item in items)\n{\n    \u2038\n}"),
        new CodeSnippet("ifel", "if / else", "if (condition)\n{\n    \u2038\n}\nelse\n{\n    \n}"),
        new CodeSnippet("tryc", "try / catch", "try\n{\n    \u2038\n}\ncatch (Exception ex)\n{\n    \n}"),
        new CodeSnippet("prop", "自动属性", "public string Name { get; set; }\u2038"),
        new CodeSnippet("cls", "类定义", "public class MyClass\n{\n    \u2038\n}"),
        new CodeSnippet("linq", "查询表达式", "var query = from item in items\n            where condition\n            select item;\u2038"),
        new CodeSnippet("sw", "switch 语句", "switch (value)\n{\n    case \u2038:\n        break;\n}"),
    };

    /// <summary>包围类片段：把选中文本（无选区时为光标所在行的内容）塞进模板的 ‷ 位置。</summary>
    public static IReadOnlyList<CodeSnippet> Surrounds { get; } = new[]
    {
        new CodeSnippet("if", "if 语句", "if (condition)\n{\n    \u2037\n}", IsSurround: true),
        new CodeSnippet("for", "for 循环", "for (var i = 0; i < length; i++)\n{\n    \u2037\n}", IsSurround: true),
        new CodeSnippet("each", "foreach 循环", "foreach (var item in items)\n{\n    \u2037\n}", IsSurround: true),
        new CodeSnippet("try", "try / catch", "try\n{\n    \u2037\n}\ncatch (Exception ex)\n{\n    \n}", IsSurround: true),
        new CodeSnippet("using", "using 块", "using (var scope = resource)\n{\n    \u2037\n}", IsSurround: true),
        new CodeSnippet("region", "region 折叠块", "#region name\n\u2037\n#endregion", IsSurround: true),
    };
}
