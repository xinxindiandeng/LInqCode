using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

public sealed partial class SyntaxTableModel : ObservableObject
{
// 选择与展开：折叠状态只记节点下标；三方选中（表格 / 关系图 / 属性栏）统一由 SelectRow 派发。
    /// <summary>展开/收起一个节点（点展开器）。</summary>
    public void Toggle(int index)
    {
        if (_snapshot is null)
        {
            return;
        }

        if (!_collapsed.Remove(index))
        {
            _collapsed.Add(index);
        }

        RebuildRows();
    }

    public void ExpandAll()
    {
        _collapsed.Clear();
        RebuildRows();
    }

    public void CollapseAll()
    {
        if (_snapshot is null)
        {
            return;
        }

        _collapsed.Clear();
        foreach (var row in _snapshot.Rows)
        {
            if (row.HasChildren)
            {
                _collapsed.Add(row.Index);
            }
        }

        // 根节点折起来会只剩一行，太狠；保留根展开。
        if (_snapshot.Rows.Count > 0)
        {
            _collapsed.Remove(_snapshot.Rows[0].Index);
        }

        RebuildRows();
    }

    /// <summary>
    /// 选中一行：更新属性栏/路径栏/关系图高亮，并把区间抛给界面去选中编辑器文本。
    /// 行号不存在（被折叠或过滤掉）时清空选中。
    /// </summary>
    public void SelectRow(int index)
    {
        if (_snapshot is null)
        {
            ClearSelection();
            return;
        }

        SyntaxRow? row = null;
        foreach (var candidate in _snapshot.Rows)
        {
            if (candidate.Index == index)
            {
                row = candidate;
                break;
            }
        }

        if (row is null)
        {
            ClearSelection();
            return;
        }

        SelectedRowIndex = index;
        Detail.Select(_snapshot, index);
        SelectionChanged?.Invoke(this, index);

        // 零宽节点（缺失的标记）也照样抛：编辑器把光标放到那个位置，用户能看到「缺在这儿」。
        SpanSelected?.Invoke(this, new SyntaxSpan(row.Start, row.Length));
    }

    /// <summary>清空三方选中（属性栏回到提示语、关系图取消高亮）。</summary>
    public void ClearSelection()
    {
        var had = SelectedRowIndex >= 0;
        SelectedRowIndex = -1;
        Detail.Clear();
        if (had)
        {
            SelectionChanged?.Invoke(this, -1);
        }
    }
}
