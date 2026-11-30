using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

public sealed partial class SyntaxTableModel : ObservableObject
{
// 关系图节点：父指针改成「最近的可见祖先」、层级按可见链重算——否则连线会指向一个不存在的方框。
    /// <summary>
    /// 把可见行转成关系图节点：父指针改成「最近可见祖先」，层级按可见链重算。
    /// </summary>
    /// <remarks>
    /// 不能直接用 <see cref="SyntaxRow.ParentIndex"/>：父行可能被折叠或被种类开关藏起来了，
    /// 那样连线会指向一个不存在的方框（布局层会把它当根，图就断成好几片）。
    /// </remarks>
    private IReadOnlyList<SyntaxGraphNode> BuildGraphNodes(List<(SyntaxRow Row, bool Expanded)> visible)
    {
        if (_snapshot is null || visible.Count == 0)
        {
            return [];
        }

        var parentByIndex = new Dictionary<int, int>(_snapshot.Rows.Count);
        foreach (var row in _snapshot.Rows)
        {
            parentByIndex[row.Index] = row.ParentIndex;
        }

        var slotByIndex = new Dictionary<int, int>(visible.Count);
        for (var slot = 0; slot < visible.Count; slot++)
        {
            slotByIndex[visible[slot].Row.Index] = slot;
        }

        var levels = new int[visible.Count];
        var nodes = new SyntaxGraphNode[visible.Count];
        for (var slot = 0; slot < visible.Count; slot++)
        {
            var row = visible[slot].Row;
            var parentSlot = -1;

            // 沿原始父链往上，第一个「也在可见集里」的祖先就是图上的父。
            var guard = 0;
            var ancestor = parentByIndex.TryGetValue(row.Index, out var declared) ? declared : -1;
            while (ancestor >= 0 && guard++ <= _snapshot.Rows.Count)
            {
                if (slotByIndex.TryGetValue(ancestor, out var candidate))
                {
                    parentSlot = candidate;
                    break;
                }

                ancestor = parentByIndex.TryGetValue(ancestor, out var next) ? next : -1;
            }

            var level = parentSlot >= 0 ? levels[parentSlot] + 1 : 0;
            levels[slot] = level;
            nodes[slot] = SyntaxGraphNode.From(
                row,
                parentSlot >= 0 ? visible[parentSlot].Row.Index : -1,
                level,
                visible[slot].Expanded);
        }

        return nodes;
    }
}
