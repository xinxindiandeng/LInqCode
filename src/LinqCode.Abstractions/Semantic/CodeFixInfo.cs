namespace LinqCode.Abstractions.Semantic;

/// <summary>代码修复的种类。标题文案由各端按本地化键拼出来，语义层不产出成品字符串。</summary>
public enum CodeFixKind
{
    /// <summary>把无法解析的名字替换成引用程序集里的全限定名。</summary>
    QualifyName,

    /// <summary>删除未使用的局部变量声明。</summary>
    RemoveUnusedVariable,
}

/// <summary>
/// 一条代码修复建议：<see cref="Detail"/> 是类名或变量名，UI 用它填充本地化标题；
/// <see cref="Edits"/> 直接交给编辑器的 ApplyEdits。
/// </summary>
public sealed record CodeFixInfo(CodeFixKind Kind, string Detail, IReadOnlyList<TextEdit> Edits);
