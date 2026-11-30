using System.Globalization;
using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

public sealed partial class SyntaxTableModel : ObservableObject
{
// 可见行组装：先攒到普通 List 再一次性换引用（逐条 Clear/Add 会在离屏泵消息时崩 Collection was modified）；文本压成单行并截断。
    private void RebuildRows()
    {
        if (_snapshot is null)
        {
            Rows = [];
            GraphNodes = [];
            GraphTitle = string.Empty;
            ClearSelection();
            return;
        }

        // 先攒到普通 List，最后一次性替换 —— 中途不能让界面看到半张表。
        var searching = !string.IsNullOrWhiteSpace(_search);
        var selection = searching ? BuildSearchSelection(_snapshot.Rows) : BuildCollapsedSelection(_snapshot.Rows);
        var rows = new List<SyntaxRowView>(selection.Count);
        foreach (var (row, expanded) in selection)
        {
            rows.Add(new SyntaxRowView(
                row.Index,
                row.DisplayKind,
                row.PropertyName,
                string.Create(CultureInfo.InvariantCulture, $"[{row.Start}..{row.End})"),
                Flatten(row.Text),
                row.Depth * IndentPerLevel,
                // 搜索时不给展开器：这时列表是「筛选结果」，不是树的子集，折叠状态没有意义。
                row.HasChildren && !searching,
                expanded,
                row.IsToken,
                row.IsTrivia,
                row.IsMissing));
        }

        Rows = rows;
        GraphNodes = BuildGraphNodes(selection);
        GraphTitle = _snapshot.Rows.Count > 0 ? _snapshot.Rows[0].DisplayKind : string.Empty;

        // 被折进去 / 被过滤掉的选中行要取消选中，否则属性栏会挂着一个表格里看不见的节点。
        if (SelectedRowIndex >= 0)
        {
            var stillVisible = false;
            foreach (var row in rows)
            {
                if (row.Index == SelectedRowIndex)
                {
                    stillVisible = true;
                    break;
                }
            }

            if (!stillVisible)
            {
                ClearSelection();
            }
        }
    }

    /// <summary>把源码文本压成单行：表格里一个换行会撑成两行，整棵树就散了。</summary>
    private static string Flatten(string text)
    {
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var character in text)
        {
            builder.Append(character switch
            {
                '\r' => string.Empty,
                '\n' => "⏎",
                '\t' => " ",
                _ => character.ToString(),
            });
        }

        // 长文本截断显示，完整内容仍在编辑器里（点行即可选中）。
        return builder.Length <= 120 ? builder.ToString() : string.Concat(builder.ToString(0, 120), "…");
    }
}
