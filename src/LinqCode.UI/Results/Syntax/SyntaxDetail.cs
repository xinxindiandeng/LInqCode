using System.Globalization;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

/// <summary>路径栏的一段：所在行号 + 显示名 + 是否首段（首段不显示分隔符）。</summary>
public sealed record SyntaxPathSegment(int RowIndex, string Label, bool IsFirst);

/// <summary>把语法树行翻译成属性面板与路径栏的数据，供 <see cref="SyntaxTreeTableView"/> 直接绑定。</summary>
public static class SyntaxDetail
{
    public static IReadOnlyList<SyntaxProperty> BuildProperties(SyntaxRow row) =>
    [
        new(Label("Results.Syntax.Kind", "Kind"), row.DisplayKind),
        new(Label("Results.Syntax.TypeName", "Roslyn Type"), row.TypeName.Length > 0 ? row.TypeName : "—"),
        new(Label("Results.Syntax.SyntaxKind", "SyntaxKind"), row.Kind),
        new(Label("Results.Syntax.PropertyName", "Property Name"), OrDash(row.PropertyName)),
        new(Label("Results.Syntax.Span", "Span"), FormattableString.Invariant($"{row.Start}..{row.End}")),
        new(Label("Results.Syntax.Length", "Length"), Number(row.Length)),
        new(Label("Results.Syntax.Type", "Type"), TypeLabel(row)),
        new(Label("Results.Syntax.Depth", "Depth"), Number(row.Depth)),
        new(Label("Results.Syntax.Children", "Children"), Number(row.ChildCount)),
        new(Label("Results.Syntax.RawKind", "RawKind"), Number(row.RawKind)),
        new(Label("Results.Syntax.Missing", "Missing"), row.IsMissing ? "✓" : "—"),
        new(Label("Results.Syntax.Text", "Text"), OrDash(row.Text)),
    ];

    public static IReadOnlyList<SyntaxPathSegment> BuildPath(SyntaxTreeIndex index, int rowIndex)
    {
        var path = index.PathOf(rowIndex);
        if (path.Count == 0)
        {
            return Array.Empty<SyntaxPathSegment>();
        }

        var segments = new SyntaxPathSegment[path.Count];
        for (var index2 = 0; index2 < path.Count; index2++)
        {
            var row = index.Rows[path[index2]];
            segments[index2] = new SyntaxPathSegment(row.Index, row.DisplayKind, index2 == 0);
        }

        return segments;
    }

    private static string TypeLabel(SyntaxRow row) => row.IsTrivia
        ? Label("Results.Syntax.Type.Trivia", "Trivia")
        : row.IsToken
            ? Label("Results.Syntax.Type.Token", "Token")
            : Label("Results.Syntax.Type.Node", "Node");

    private static string OrDash(string value) => value.Length == 0 ? "—" : value;

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Label(string key, string fallback) =>
        LocalizationHub.Current?[key] ?? fallback;
}
