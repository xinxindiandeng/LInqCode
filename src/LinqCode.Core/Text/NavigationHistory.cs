namespace LinqCode.Core.Text;

/// <summary>
/// 编辑位置的前后导航历史（浏览器式的 back / forward 双栈）。
/// </summary>
/// <remarks>
/// 放在内核是为了让 WPF 与 Avalonia 两个编辑器的 Alt+←/→ 行为完全一致——
/// 这类"栈什么时候清空、重复落点要不要记"的细节，各写一份必然分叉。
/// 只记文档偏移，不认识编辑器：调用方负责把偏移换算成选区与滚动。
/// </remarks>
public sealed class NavigationHistory
{
    private readonly List<int> _back = [];
    private readonly List<int> _forward = [];

    /// <summary>记录"用户来到了这个位置"。连续同一个偏移只记一次，避免原地跳转也能回退。</summary>
    public void Push(int offset)
    {
        if (offset < 0)
        {
            return;
        }

        if (_back.Count > 0 && _back[^1] == offset)
        {
            return;
        }

        _back.Add(offset);
        // 新的导航动作让"前进"失效，与浏览器一致。
        _forward.Clear();
    }

    /// <summary>
    /// 回到上一处。<paramref name="currentOffset"/> 是当前真实光标位置：
    /// 它与历史末尾不一致时（用户手动移动过光标）先补记，否则回退会跳过这一段。
    /// </summary>
    public int? Back(int currentOffset)
    {
        if (_back.Count == 0)
        {
            return null;
        }

        if (currentOffset >= 0 && _back[^1] != currentOffset)
        {
            _back.Add(currentOffset);
        }

        if (_back.Count < 2)
        {
            return null;
        }

        _back.RemoveAt(_back.Count - 1);
        var target = _back[^1];
        _forward.Add(currentOffset);
        return target;
    }

    /// <summary>回到下一处；没有前进历史时返回 null（菜单据此保持禁用）。</summary>
    public int? Forward(int currentOffset)
    {
        if (_forward.Count == 0)
        {
            return null;
        }

        var target = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        _back.Add(target);
        return target;
    }

    public bool CanGoBack => _back.Count >= 2;

    public bool CanGoForward => _forward.Count > 0;

    public void Clear()
    {
        _back.Clear();
        _forward.Clear();
    }
}
