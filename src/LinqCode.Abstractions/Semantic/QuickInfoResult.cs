namespace LinqCode.Abstractions.Semantic;

/// <summary>悬停信息；Start/Length 为符号在用户代码中的范围。</summary>
/// <param name="Text">
/// 主签名：类型给"完整名"，成员给"返回类型 + 成员签名"。界面把它排成等宽字体的首行。
/// </param>
/// <param name="Documentation">XML 文档注释里的 <c>&lt;summary&gt;</c>；引用程序集没带文档时为 null。</param>
/// <param name="Kind">分类的中文名（类/接口/方法/属性…），界面用它做标签。</param>
/// <param name="QualifiedName">完整名，如 <c>System.Collections.Generic.List&lt;int&gt;</c>。</param>
/// <param name="Container">所在命名空间（类型）或声明类型（成员）；没有则为 null。</param>
/// <param name="AssemblyName">符号来自哪个程序集，用来解释"为什么这里是这个版本"。</param>
public sealed record QuickInfoResult(
    string Text,
    int Start,
    int Length,
    string? Documentation = null,
    string? Kind = null,
    string? QualifiedName = null,
    string? Container = null,
    string? AssemblyName = null);
