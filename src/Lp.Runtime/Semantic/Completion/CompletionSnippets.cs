namespace Lp.Runtime.Semantic.Completion;

/// <summary>代码片段：输入快捷键即可展开的模板。<see cref="CaretOffset"/> 是展开后插入符的落点。</summary>
public sealed record CompletionSnippet(string Shortcut, string Description, string Template, int CaretOffset);

/// <summary>
/// 常用片段表（借鉴 dnSpy 的 CodeSnippets 与 LINQPad 的快捷键习惯）。
/// </summary>
/// <remarks>
/// 模板统一用 <c>\n</c> 换行、每层 4 空格缩进；多行模板由编辑器按当前行缩进重新排版，
/// 这里只描述"相对缩进"，不掺入宿主缩进。
/// 【关键取舍】快捷键刻意避开关键字（不用 <c>for</c>/<c>if</c>/<c>class</c> 这类名字）：
/// 补全列表里若同时出现关键字和同名片段，用户按 Enter 时会行为不确定——是插入关键字还是整段模板？
/// 换成 <c>fori</c>/<c>each</c>/<c>cls</c> 之后两者不再打架。
/// </remarks>
public static class CompletionSnippets
{
    private const char Caret = '\u2038';

    public static IReadOnlyList<CompletionSnippet> All { get; } = new[]
    {
        Define("cw", "Console.WriteLine()", "Console.WriteLine(\u2038);"),
        Define("dump", "输出到结果区", "value.Dump(\u2038);"),
        Define("fori", "带下标的 for 循环", "for (var i = 0; i < length; i++)\n{\n    \u2038\n}"),
        Define("each", "遍历集合", "foreach (var item in items)\n{\n    \u2038\n}"),
        Define("ifel", "if / else", "if (condition)\n{\n    \u2038\n}\nelse\n{\n    \n}"),
        Define("tryc", "try / catch", "try\n{\n    \u2038\n}\ncatch (Exception ex)\n{\n    \n}"),
        Define("prop", "自动属性", "public string Name { get; set; }\u2038"),
        Define("cls", "类定义", "public class MyClass\n{\n    \u2038\n}"),
        Define("linq", "查询表达式", "var query = from item in items\n            where condition\n            select item;\u2038"),
        Define("sw", "switch 语句", "switch (value)\n{\n    case \u2038:\n        break;\n}"),
    };

    /// <summary>按快捷键前缀挑片段（不区分大小写，列表里只给前缀命中的）。</summary>
    public static IEnumerable<CompletionSnippet> Match(string prefix) =>
        prefix.Length == 0
            ? Array.Empty<CompletionSnippet>()
            : All.Where(snippet => snippet.Shortcut.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static CompletionSnippet Define(string shortcut, string description, string template)
    {
        var index = template.IndexOf(Caret);
        return new CompletionSnippet(shortcut, description, template.Remove(index, 1), index);
    }
}
