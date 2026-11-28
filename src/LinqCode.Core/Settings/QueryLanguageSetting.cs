using LinqCode.Core.Queries;

namespace LinqCode.Core.Settings;

/// <summary>
/// 「新建查询的默认语言」的取值换算：设置文件里存稳定的小写名，
/// 两个前端各自换算成自己的表示（WPF 用 <see cref="QueryKind"/>，Arc 用工具栏标签）。
/// </summary>
public static class QueryLanguageSetting
{
    /// <summary>稳定名 → 查询种类；未知值按表达式处理（与旧配置的默认行为一致）。</summary>
    public static QueryKind ToKind(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "program" => QueryKind.Program,
        "statements" => QueryKind.Statements,
        "sql" => QueryKind.Sql,
        _ => QueryKind.Expression,
    };

    /// <summary>查询种类 → Arc 工具栏的语言标签（与 <c>ArcDocument.LanguageOptions</c> 一致）。</summary>
    public static string ToDisplayName(string? value) => ToKind(value) switch
    {
        QueryKind.Program => "C# Program",
        QueryKind.Statements => "C# Statement(s)",
        QueryKind.Sql => "SQL",
        _ => "C# Expression",
    };

    /// <summary>查询种类 → 稳定名；用于把当前标签的语言反推回设置值。</summary>
    public static string FromKind(QueryKind kind) => kind switch
    {
        QueryKind.Program => "program",
        QueryKind.Statements => "statements",
        QueryKind.Sql => "sql",
        _ => "expression",
    };
}
