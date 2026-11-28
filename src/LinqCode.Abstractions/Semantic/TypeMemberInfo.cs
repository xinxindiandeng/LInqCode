namespace LinqCode.Abstractions.Semantic;

/// <summary>
/// 「转到成员」列表里的一项：成员名、符号类别与可跳转区间（文档偏移）。
/// UI 只拿到这些值，不认识 Roslyn 符号。
/// </summary>
public sealed record TypeMemberInfo(string Name, string Kind, SourceRange Range);
