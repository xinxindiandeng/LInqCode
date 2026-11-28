namespace LinqCode.Abstractions.Snippets;

/// <summary>
/// 代码片段模板。模板里的 <c>\u2038</c>（‸）标展开后插入符的落点，
/// <c>\u2037</c>（‷）标包围时选中文本的落点（仅 <see cref="IsSurround"/> 的片段用）。
/// </summary>
public sealed record CodeSnippet(string Shortcut, string Description, string Template, bool IsSurround = false);
