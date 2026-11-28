using System.Globalization;
using LinqCode.Abstractions.Inspection;

namespace LinqCode.UI.Results;

/// <summary>关系图中一个方框的语义角色，决定配色。</summary>
public enum SyntaxNodeRole
{
    /// <summary>语法节点（<c>XxxSyntax</c>）。</summary>
    Node,

    /// <summary>标记（关键字、标识符、标点…）。</summary>
    Token,

    /// <summary>琐碎（空白、换行、注释、指令）。</summary>
    Trivia,
}

/// <summary>
/// 关系图的布局输入：一个可见行 + 最近可见祖先 + 可见层级。
/// 只描述「画什么」，位置由 <see cref="SyntaxGraphLayout"/> 计算。
/// </summary>
public sealed record SyntaxGraphInput(
    int RowIndex,
    int ParentRowIndex,
    int Level,
    string Label,
    string Detail,
    SyntaxNodeRole Role,
    bool HasChildren,
    bool IsExpanded)
{
    /// <summary>方框标签最大字符数，超出以省略号截断（完整内容在悬停提示里）。</summary>
    public const int MaxLabelLength = 26;

    public static SyntaxGraphInput From(SyntaxRow row, int parentRowIndex, int level, bool isExpanded) => new(
        row.Index,
        parentRowIndex,
        level,
        LabelFor(row),
        DetailFor(row),
        RoleOf(row),
        row.HasChildren,
        isExpanded);

    public static SyntaxNodeRole RoleOf(SyntaxRow row) => row.IsTrivia
        ? SyntaxNodeRole.Trivia
        : row.IsToken
            ? SyntaxNodeRole.Token
            : SyntaxNodeRole.Node;

    /// <summary>
    /// 节点用类型名（<c>CompilationUnitSyntax</c>）；标记优先显示源码文本（<c>void</c>、<c>Main</c>、<c>{</c>），
    /// 这样图和源码的对应关系比一串 <c>*Token</c> 更好认；琐碎去掉 <c>Trivia</c> 后缀让方框更窄。
    /// </summary>
    private static string LabelFor(SyntaxRow row)
    {
        var label = row switch
        {
            { IsToken: true, Text.Length: > 0 } => row.Text,
            { IsTrivia: true } => TriviaLabel(row),
            _ => row.DisplayKind,
        };

        return label.Length <= MaxLabelLength
            ? label
            : string.Concat(label.AsSpan(0, MaxLabelLength - 1), "…");
    }

    private static string TriviaLabel(SyntaxRow row)
    {
        const string suffix = "Trivia";
        var kind = row.DisplayKind;
        return kind.EndsWith(suffix, StringComparison.Ordinal) && kind.Length > suffix.Length
            ? kind[..^suffix.Length]
            : kind;
    }

    private static string DetailFor(SyntaxRow row)
    {
        var span = string.Create(CultureInfo.InvariantCulture, $"[{row.Start}..{row.End}]");
        var text = row.Text.Length > 0 ? $"  {row.Text}" : string.Empty;
        var property = row.PropertyName.Length > 0 ? $" · {row.PropertyName}" : string.Empty;
        return $"{row.DisplayKind}{property} · {span}{text}";
    }
}
