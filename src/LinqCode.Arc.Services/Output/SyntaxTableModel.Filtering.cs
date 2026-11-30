using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

public sealed partial class SyntaxTableModel : ObservableObject
{
// 可见性判据：折叠只跳子树（按深度一次遍历，不建树）；搜索忽略折叠但要带祖先链，否则缩进跳级。
    /// <summary>
    /// 非搜索：按折叠状态过滤。<b>折叠不删行、只跳过子树</b>——
    /// 先序遍历里，深度大于被折叠节点的行都属于它，记住那个深度即可，不必建树。
    /// </summary>
    private List<(SyntaxRow Row, bool Expanded)> BuildCollapsedSelection(IReadOnlyList<SyntaxRow> source)
    {
        var result = new List<(SyntaxRow, bool)>(source.Count);
        var skipDeeperThan = int.MaxValue;

        foreach (var row in source)
        {
            if (row.Depth > skipDeeperThan)
            {
                continue;
            }

            skipDeeperThan = int.MaxValue;
            var collapsed = _collapsed.Contains(row.Index);
            if (collapsed)
            {
                skipDeeperThan = row.Depth;
            }

            if (!IsVisibleByKind(row))
            {
                continue;
            }

            result.Add((row, !collapsed));
        }

        return result;
    }

    /// <summary>
    /// 搜索：<b>忽略折叠</b>（否则搜到的行可能藏在折叠里，用户会以为没搜到），
    /// 并把命中行的<b>祖先链</b>一起带上——只列命中行的话缩进会跳级，看不出它在哪。
    /// </summary>
    private List<(SyntaxRow Row, bool Expanded)> BuildSearchSelection(IReadOnlyList<SyntaxRow> source)
    {
        var keep = new HashSet<int>();
        var ancestors = new List<SyntaxRow>();
        foreach (var row in source)
        {
            if (ancestors.Count > row.Depth)
            {
                ancestors.RemoveRange(row.Depth, ancestors.Count - row.Depth);
            }

            if (Matches(row))
            {
                keep.Add(row.Index);
                foreach (var ancestor in ancestors)
                {
                    keep.Add(ancestor.Index);
                }
            }

            ancestors.Add(row);
        }

        var result = new List<(SyntaxRow, bool)>(keep.Count);
        foreach (var row in source)
        {
            if (keep.Contains(row.Index) && IsVisibleByKind(row))
            {
                result.Add((row, false));
            }
        }

        return result;
    }

    /// <summary>三个复选框决定哪些「种类」上桌：琐碎优先判（它也可能同时是标记）。</summary>
    private bool IsVisibleByKind(SyntaxRow row) => row.IsTrivia
        ? ShowTrivia
        : row.IsToken
            ? ShowTokens
            : ShowNodes;

    private bool Matches(SyntaxRow row) =>
        row.DisplayKind.Contains(_search, StringComparison.OrdinalIgnoreCase)
        || row.PropertyName.Contains(_search, StringComparison.OrdinalIgnoreCase)
        || row.Text.Contains(_search, StringComparison.OrdinalIgnoreCase);
}
