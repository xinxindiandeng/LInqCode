using LinqCode.Abstractions.Snippets;

namespace LinqCode.Runtime.Semantic.Completion;

/// <summary>代码片段：输入快捷键即可展开的模板。<see cref="CaretOffset"/> 是展开后插入符的落点。</summary>
public sealed record CompletionSnippet(string Shortcut, string Description, string Template, int CaretOffset);

/// <summary>
/// 补全列表里的片段表。模板本身来自 <see cref="SnippetCatalog"/>，
/// 编辑器命令（插入片段）与补全共用同一份，避免两处模板各改各的。
/// </summary>
public static class CompletionSnippets
{
    public static IReadOnlyList<CompletionSnippet> All { get; } = SnippetCatalog.Inserts
        .Select(snippet => Define(snippet.Shortcut, snippet.Description, snippet.Template))
        .ToArray();

    /// <summary>按快捷键前缀挑片段（不区分大小写，列表里只给前缀命中的）。</summary>
    public static IEnumerable<CompletionSnippet> Match(string prefix) =>
        prefix.Length == 0
            ? Array.Empty<CompletionSnippet>()
            : All.Where(snippet => snippet.Shortcut.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static CompletionSnippet Define(string shortcut, string description, string template)
    {
        var index = template.IndexOf(SnippetCatalog.CaretMark);
        return new CompletionSnippet(shortcut, description, template.Remove(index, 1), index);
    }
}
