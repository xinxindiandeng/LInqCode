using LinqCode.Abstractions.Inspection;

namespace LinqCode.UI.Results;

/// <summary>语法树的节点/标记/琐碎计数。</summary>
public readonly record struct SyntaxTreeStats(int Nodes, int Tokens, int Trivia);

/// <summary>
/// 语法树快照的索引层：把「先序行集合」整理成父子索引，并提供
/// 过滤（节点/标记/琐碎）、展开状态与搜索关键字下的可见行扁平化，
/// 以及关系图所需的「最近可见祖先」映射。
/// 纯计算、无 WPF 依赖，单测可以直接构造快照验证。
/// </summary>
public sealed class SyntaxTreeIndex
{
    private readonly int[] _parent;
    private readonly int[][] _children;

    public SyntaxTreeIndex(SyntaxTreeSnapshot? snapshot)
    {
        Rows = snapshot?.Rows ?? Array.Empty<SyntaxRow>();
        Truncated = snapshot?.Truncated == true;
        _parent = new int[Rows.Count];
        var counts = new int[Rows.Count];
        for (var index = 0; index < Rows.Count; index++)
        {
            var declared = Rows[index].ParentIndex;
            _parent[index] = declared >= 0 && declared < Rows.Count ? declared : -1;
            if (_parent[index] >= 0)
            {
                counts[_parent[index]]++;
            }
        }

        _children = new int[Rows.Count][];
        var cursor = new int[Rows.Count];
        for (var index = 0; index < Rows.Count; index++)
        {
            if (counts[index] > 0)
            {
                _children[index] = new int[counts[index]];
            }
        }

        for (var index = 0; index < Rows.Count; index++)
        {
            var parent = _parent[index];
            if (parent >= 0)
            {
                _children[parent][cursor[parent]++] = index;
            }
        }
    }

    public IReadOnlyList<SyntaxRow> Rows { get; }

    public int Count => Rows.Count;

    public bool IsEmpty => Rows.Count == 0;

    public bool Truncated { get; }

    public int RootIndex => Rows.Count > 0 ? 0 : -1;

    public bool HasChildren(int index) =>
        index >= 0 && index < _children.Length && _children[index].Length > 0;

    public IReadOnlyList<int> ChildrenOf(int index) =>
        index >= 0 && index < _children.Length && _children[index] is { } children
            ? children
            : Array.Empty<int>();

    public int ParentOf(int index) =>
        index >= 0 && index < _parent.Length ? _parent[index] : -1;

    /// <summary>整棵树（不受过滤影响）的节点/标记/琐碎计数，用于工具条右侧统计。</summary>
    public SyntaxTreeStats GetStats()
    {
        var nodes = 0;
        var tokens = 0;
        var trivia = 0;
        foreach (var row in Rows)
        {
            if (row.IsTrivia)
            {
                trivia++;
            }
            else if (row.IsToken)
            {
                tokens++;
            }
            else
            {
                nodes++;
            }
        }

        return new SyntaxTreeStats(nodes, tokens, trivia);
    }

    /// <summary>从根到该行的祖先链（含自身），用于面包屑与关系图定位。</summary>
    public IReadOnlyList<int> PathOf(int index)
    {
        if (index < 0 || index >= Count)
        {
            return Array.Empty<int>();
        }

        var path = new List<int>(8);
        for (var current = index; current >= 0; current = _parent[current])
        {
            path.Add(current);
        }

        path.Reverse();
        return path;
    }

    /// <summary>
    /// 按当前展开集合与可见性过滤，返回先序可见行。
    /// 搜索关键字非空时，只保留命中行及其祖先链（祖先自动展开）。
    /// </summary>
    public List<SyntaxRow> Flatten(ISet<int> expanded, Func<SyntaxRow, bool> isVisible, string? query)
    {
        var result = new List<SyntaxRow>(Math.Min(Count, 512));
        if (Count == 0)
        {
            return result;
        }

        var filter = query?.Trim() ?? string.Empty;
        if (filter.Length == 0)
        {
            AppendVisible(result, RootIndex, expanded, isVisible, reveal: null);
            return result;
        }

        var reveal = new bool[Count];
        var matched = false;
        for (var index = 0; index < Count; index++)
        {
            var row = Rows[index];
            if (!isVisible(row) || !Matches(row, filter))
            {
                continue;
            }

            matched = true;
            for (var ancestor = index; ancestor >= 0; ancestor = _parent[ancestor])
            {
                reveal[ancestor] = true;
            }
        }

        if (matched)
        {
            AppendVisible(result, RootIndex, expanded, isVisible, reveal);
        }

        return result;
    }

    /// <summary>
    /// 把可见行转成关系图输入：父指针改成「最近可见祖先」，层级按可见链重算，
    /// 保证关闭标记过滤后图仍然是连通的树。
    /// </summary>
    public IReadOnlyList<SyntaxGraphInput> BuildGraph(IReadOnlyList<SyntaxRow> visibleRows, ISet<int> expanded)
    {
        if (visibleRows.Count == 0)
        {
            return Array.Empty<SyntaxGraphInput>();
        }

        var position = new Dictionary<int, int>(visibleRows.Count);
        for (var slot = 0; slot < visibleRows.Count; slot++)
        {
            position[visibleRows[slot].Index] = slot;
        }

        var levels = new int[visibleRows.Count];
        var inputs = new SyntaxGraphInput[visibleRows.Count];
        for (var slot = 0; slot < visibleRows.Count; slot++)
        {
            var row = visibleRows[slot];
            var parentSlot = -1;
            for (var ancestor = _parent[row.Index]; ancestor >= 0; ancestor = _parent[ancestor])
            {
                if (position.TryGetValue(ancestor, out var candidate))
                {
                    parentSlot = candidate;
                    break;
                }
            }

            var level = parentSlot >= 0 ? levels[parentSlot] + 1 : 0;
            levels[slot] = level;
            var parentIndex = parentSlot >= 0 ? visibleRows[parentSlot].Index : -1;
            inputs[slot] = SyntaxGraphInput.From(row, parentIndex, level, expanded.Contains(row.Index));
        }

        return inputs;
    }

    private void AppendVisible(
        List<SyntaxRow> result,
        int index,
        ISet<int> expanded,
        Func<SyntaxRow, bool> isVisible,
        bool[]? reveal)
    {
        if (index < 0 || index >= Count)
        {
            return;
        }

        if (!isVisible(Rows[index]))
        {
            // 隐藏的行连同子树一起隐藏：关闭标记时不该出现悬空的琐碎行。
            return;
        }

        if (reveal is not null && !reveal[index])
        {
            return;
        }

        result.Add(Rows[index]);
        if (reveal is null && !expanded.Contains(index))
        {
            return;
        }

        foreach (var child in _children[index])
        {
            AppendVisible(result, child, expanded, isVisible, reveal);
        }
    }

    private static bool Matches(SyntaxRow row, string filter) =>
        row.DisplayKind.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || row.PropertyName.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || row.Text.Contains(filter, StringComparison.OrdinalIgnoreCase);
}
