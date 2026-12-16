using System.Globalization;
using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

/// <summary>属性栏的一行：名字 + 值（值可能是空串以外的任意文本）。</summary>
public sealed record SyntaxProperty(string Name, string Value);

/// <summary>路径栏的一段：所在行号 + 显示名 + 是否首段（首段不显示分隔符）。</summary>
public sealed record SyntaxPathSegment(int RowIndex, string Label, bool IsFirst);

/// <summary>
/// 语法页右侧的属性栏 + 底部路径栏。
/// </summary>
/// <remarks>
/// 数据全部取自 <see cref="SyntaxRow"/>（原始快照行），不用表格里的 <see cref="SyntaxRowView"/>：
/// 表格行为了显示把文本压平、把区间格式化了，而属性栏要看的是「原值」（长度、层级、RawKind…）。
/// </remarks>
public sealed class SyntaxDetailModel : ObservableObject
{
    private SyntaxTreeSnapshot? _cached;
    private Dictionary<int, int> _positionByIndex = [];
    private IReadOnlyList<SyntaxProperty> _properties = [];
    private IReadOnlyList<SyntaxPathSegment> _path = [];

    /// <summary>选中行的 12 项属性；没选中时为空。</summary>
    public IReadOnlyList<SyntaxProperty> Properties
    {
        get => _properties;
        private set
        {
            _properties = value;
            RaisePropertyChanged(nameof(Properties));
            RaisePropertyChanged(nameof(HasSelection));
        }
    }

    /// <summary>从根到选中行的祖先链（含自身），点任一级可跳过去。</summary>
    public IReadOnlyList<SyntaxPathSegment> Path
    {
        get => _path;
        private set
        {
            _path = value;
            RaisePropertyChanged(nameof(Path));
        }
    }

    public bool HasSelection => Properties.Count > 0;

    /// <summary>没选中时的提示（属性栏右侧那行灰字）。</summary>
    public string Hint => Loc("Results.Syntax.SelectRow", "在左侧表格或中间关系图里点一个节点，这里显示它的属性。");

    /// <summary>选中某一行：填属性与路径。行号不存在时等同 <see cref="Clear"/>。</summary>
    public void Select(SyntaxTreeSnapshot? snapshot, int rowIndex)
    {
        if (snapshot is null || snapshot.Rows.Count == 0)
        {
            Clear();
            return;
        }

        EnsurePositions(snapshot);
        if (!_positionByIndex.TryGetValue(rowIndex, out var position))
        {
            Clear();
            return;
        }

        Properties = BuildProperties(snapshot.Rows[position]);
        Path = BuildPath(snapshot, position);
    }

    public void Clear()
    {
        Properties = [];
        Path = [];
    }

    /// <summary>属性用固定顺序：挪到另一个节点时，同一项还在同一行，便于对照。</summary>
    private static IReadOnlyList<SyntaxProperty> BuildProperties(SyntaxRow row) =>
    [
        new(Loc("Results.Syntax.Kind", "种类"), row.DisplayKind),
        new(Loc("Results.Syntax.TypeName", "Roslyn 类型"), row.TypeName.Length > 0 ? row.TypeName : "—"),
        new(Loc("Results.Syntax.SyntaxKind", "SyntaxKind"), row.Kind),
        new(Loc("Results.Syntax.PropertyName", "属性名"), OrDash(row.PropertyName)),
        new(Loc("Results.Syntax.Span", "位置"), FormattableString.Invariant($"{row.Start}..{row.End}")),
        new(Loc("Results.Syntax.Length", "长度"), Number(row.Length)),
        new(Loc("Results.Syntax.Type", "类型"), TypeLabel(row)),
        new(Loc("Results.Syntax.Depth", "层级"), Number(row.Depth)),
        new(Loc("Results.Syntax.Children", "子节点"), Number(row.ChildCount)),
        new(Loc("Results.Syntax.RawKind", "RawKind"), Number(row.RawKind)),
        new(Loc("Results.Syntax.Missing", "缺失"), row.IsMissing ? "✓" : "—"),
        new(Loc("Results.Syntax.Text", "文本"), OrDash(row.Text)),
    ];

    /// <summary>沿 <see cref="SyntaxRow.ParentIndex"/> 上行再反转，得到「根 → 选中行」。</summary>
    private static IReadOnlyList<SyntaxPathSegment> BuildPath(SyntaxTreeSnapshot snapshot, int position)
    {
        var chain = new List<int>(8);
        var current = position;

        // 加个上限：ParentIndex 是外部数据，万一是环也不至于把进程转死。
        for (var guard = 0; current >= 0 && current < snapshot.Rows.Count && guard <= snapshot.Rows.Count; guard++)
        {
            chain.Add(current);
            current = snapshot.Rows[current].ParentIndex;
        }

        chain.Reverse();
        var segments = new SyntaxPathSegment[chain.Count];
        for (var index = 0; index < chain.Count; index++)
        {
            var row = snapshot.Rows[chain[index]];
            segments[index] = new SyntaxPathSegment(row.Index, row.DisplayKind, index == 0);
        }

        return segments;
    }

    private void EnsurePositions(SyntaxTreeSnapshot snapshot)
    {
        if (ReferenceEquals(_cached, snapshot))
        {
            return;
        }

        _cached = snapshot;
        _positionByIndex = new Dictionary<int, int>(snapshot.Rows.Count);
        for (var position = 0; position < snapshot.Rows.Count; position++)
        {
            _positionByIndex[snapshot.Rows[position].Index] = position;
        }
    }

    private static string TypeLabel(SyntaxRow row) => row.IsTrivia
        ? Loc("Results.Syntax.Type.Trivia", "琐碎")
        : row.IsToken
            ? Loc("Results.Syntax.Type.Token", "标记")
            : Loc("Results.Syntax.Type.Node", "节点");

    private static string OrDash(string value) => value.Length == 0 ? "—" : value;

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;
}
