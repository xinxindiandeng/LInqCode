using System.Text.RegularExpressions;

namespace LinqCode.Core.Queries;

/// <summary>判定查询种类。显式 Kind 优先；无头部时按代码形态推断。</summary>
public static partial class QueryKindDetector
{
    /// <summary>代码里是否已有 Main 方法（含顶层局部函数写法），供切换 Program 模式时判断要不要补骨架。</summary>
    public static bool HasMainMethod(string? code) =>
        !string.IsNullOrWhiteSpace(code) && MainMethodRegex().IsMatch(code);

    public static QueryKind Detect(QueryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Header.KindWasSpecified)
        {
            return document.Header.Kind;
        }

        var code = document.Code;
        if (string.IsNullOrWhiteSpace(code))
        {
            return QueryKind.Expression;
        }

        if (SelectStatementRegex().IsMatch(code))
        {
            return QueryKind.Sql;
        }

        if (MainMethodRegex().IsMatch(code))
        {
            return QueryKind.Program;
        }

        if (TopLevelStatementRegex().IsMatch(code))
        {
            return QueryKind.Statements;
        }

        return QueryKind.Expression;
    }

    [GeneratedRegex(@"^\s*(select|with)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex SelectStatementRegex();

    [GeneratedRegex(@"\b(static\s+)?(async\s+)?(void|Task|Task<[^>]+>|int)\s+Main\s*\(", RegexOptions.Multiline)]
    private static partial Regex MainMethodRegex();

    [GeneratedRegex(
        @"^\s*(var|int|string|double|decimal|bool|foreach|for|while|if|switch|return|using|await|try)\b|;\s*$",
        RegexOptions.Multiline)]
    private static partial Regex TopLevelStatementRegex();
}
