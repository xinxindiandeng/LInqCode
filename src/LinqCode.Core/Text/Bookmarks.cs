namespace LinqCode.Core.Text;

/// <summary>
/// 单个文档的书签集合：编号书签 1–9 加无名书签，全部按行号记录。
/// </summary>
/// <remarks>
/// 参考实现有 22 条书签命令（切换 / 上一下一 / 清空 / 设置 1–9 / 转到 1–9），这里只提供它们共用的状态机，
/// 快捷键与菜单由两个前端各自接。
/// <para>
/// ponytail: 只存行号，不跟随文本编辑平移。行被删除后由调用方按当前行数调用 <see cref="Trim"/> 收缩；
/// 升级路径是改成记录文档偏移并在 DocumentChanged 里做区间调整，可让书签跟着文本一起移动。
/// </para>
/// </remarks>
public sealed class Bookmarks
{
    /// <summary>编号书签的数量（参考实现为 1–9）。</summary>
    public const int SlotCount = 9;

    private readonly Dictionary<int, int> _numbered = new();
    private readonly HashSet<int> _plain = new();

    public bool IsEmpty => _numbered.Count == 0 && _plain.Count == 0;

    /// <summary>全部书签行号，升序去重；渲染边栏与“下一处/上一处”都以它为准。</summary>
    public IReadOnlyList<int> Lines =>
        _numbered.Values.Concat(_plain).Distinct().OrderBy(line => line).ToArray();

    /// <summary>该行是否有书签（编号或无名都算）。</summary>
    public bool Contains(int line) => _plain.Contains(line) || _numbered.ContainsValue(line);

    /// <summary>取编号书签所在行；未设置返回 <c>null</c>。</summary>
    public int? GetSlot(int slot) =>
        _numbered.TryGetValue(slot, out var line) ? line : null;

    /// <summary>设置编号书签：该行原有书签先清掉，同一编号的旧位置也一并覆盖。</summary>
    public void Set(int slot, int line)
    {
        if (slot is < 1 or > SlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, $"书签编号必须在 1–{SlotCount} 之间。");
        }

        RemoveAt(line);
        _numbered[slot] = line;
    }

    /// <summary>切换无名书签；该行已有书签（含编号）时改为删除。返回切换后是否存在书签。</summary>
    public bool Toggle(int line)
    {
        if (Contains(line))
        {
            RemoveAt(line);
            return false;
        }

        _plain.Add(line);
        return true;
    }

    /// <summary>删除该行的全部书签（编号或无名）。</summary>
    public bool RemoveAt(int line)
    {
        var removed = _plain.Remove(line);
        foreach (var slot in _numbered.Where(pair => pair.Value == line).Select(pair => pair.Key).ToArray())
        {
            _numbered.Remove(slot);
            removed = true;
        }

        return removed;
    }

    public void Clear()
    {
        _numbered.Clear();
        _plain.Clear();
    }

    /// <summary>丢弃超过当前行数的书签：文本删短后不会再显示出来。</summary>
    public void Trim(int lineCount)
    {
        _plain.RemoveWhere(line => line > lineCount);
        foreach (var slot in _numbered.Where(pair => pair.Value > lineCount).Select(pair => pair.Key).ToArray())
        {
            _numbered.Remove(slot);
        }
    }

    /// <summary>下一处书签：严格大于当前行，没有则回绕到最小；空集合返回 <c>null</c>。</summary>
    public int? Next(int line)
    {
        int? next = null;
        int? first = null;
        foreach (var candidate in Lines)
        {
            first ??= candidate;
            if (candidate > line && (next is null || candidate < next))
            {
                next = candidate;
            }
        }

        return next ?? first;
    }

    /// <summary>上一处书签：严格小于当前行，没有则回绕到最大；空集合返回 <c>null</c>。</summary>
    public int? Previous(int line)
    {
        int? previous = null;
        int? last = null;
        foreach (var candidate in Lines)
        {
            last = candidate;
            if (candidate < line)
            {
                previous = candidate;
            }
        }

        return previous ?? last;
    }
}
