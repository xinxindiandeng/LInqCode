namespace LinqCode.Core.Text;

/// <summary>
/// 多光标（多选区）状态机：把相同的多处文本同时选中，输入时一起改写。
/// </summary>
/// <remarks>
/// AvalonEdit 与 AvaloniaEdit 都没有原生多光标，所以这里只维护"若干等长区间"这份状态，
/// 绘制与按键分发由两个前端各自做。
/// <para>
/// ponytail: 区间按文档偏移记录，不随编辑自动平移——任何一次普通编辑都会由前端整体清空多选区，
/// 与 VS Code「编辑后收成一个光标」的观感一致。升级路径是记录 anchor/position 对并做区间调整。
/// </para>
/// </remarks>
public sealed class MultiSelection
{
    /// <summary>匹配时区分大小写并整字匹配：选中的是标识符时，"Foo" 不该带上 "foo" 或 "FooBar"。</summary>
    private static readonly TextSearchOptions Options = new(MatchCase: true, WholeWord: true);

    private readonly List<TextMatch> _ranges = [];

    /// <summary>激活意味着至少两处：只有一处时仍是普通选区，快捷键应退回编辑器默认行为。</summary>
    public bool IsActive => _ranges.Count > 1;

    public IReadOnlyList<TextMatch> Ranges => _ranges;

    public void Clear() => _ranges.Clear();

    /// <summary>整体换成给定的若干处（批量编辑后把光标位置写回来）。</summary>
    public void Set(IEnumerable<TextMatch> ranges)
    {
        _ranges.Clear();
        _ranges.AddRange(ranges);
    }

    /// <summary>用当前选区作为第一处；空选区返回 <c>false</c>（调用方可以先扩成整个单词）。</summary>
    public bool Begin(TextMatch primary)
    {
        _ranges.Clear();
        if (primary.Length <= 0)
        {
            return false;
        }

        _ranges.Add(primary);
        return true;
    }

    /// <summary>
    /// 把下一处相同文本加入多选区：从最后加入的一处往后找，到头后绕回文档开头。
    /// 没有可加入的新位置（已全部选中）时返回 <c>false</c>。
    /// </summary>
    public bool AddNext(string? text)
    {
        if (_ranges.Count == 0 || Pattern(text) is not { } pattern)
        {
            return false;
        }

        var start = _ranges[^1].End;

        // 先把起点之后的按序试一遍，再绕回开头；跳过已选中的那些。
        foreach (var match in TextSearch.FindAll(text, pattern, Options)
                     .OrderBy(match => match.Offset >= start ? 0 : 1)
                     .ThenBy(match => match.Offset))
        {
            if (!Contains(match))
            {
                _ranges.Add(match);
                return true;
            }
        }

        return false;
    }

    /// <summary>把文档里所有相同文本一次性加入。</summary>
    public void AddAll(string? text)
    {
        if (_ranges.Count == 0 || Pattern(text) is not { } pattern)
        {
            return;
        }

        foreach (var match in TextSearch.FindAll(text, pattern, Options))
        {
            if (!Contains(match))
            {
                _ranges.Add(match);
            }
        }
    }

    /// <summary>撤销最后加入的一处；只剩一处或已空时返回 <c>false</c>。</summary>
    public bool RemoveLast()
    {
        if (_ranges.Count <= 1)
        {
            return false;
        }

        _ranges.RemoveAt(_ranges.Count - 1);
        return IsActive;
    }

    /// <summary>把每处选区替换成 <paramref name="replacement"/>，返回新文本与编辑后应落的光标。</summary>
    /// <remarks>
    /// 从后往前改，前面区间的偏移不会被这次的插入/删除带偏；光标位置再按累计增量正序算出。
    /// </remarks>
    public static (string Text, IReadOnlyList<TextMatch> Carets) ApplyReplace(
        string? text,
        IReadOnlyList<TextMatch> ranges,
        string? replacement)
    {
        var source = text ?? string.Empty;
        var insert = replacement ?? string.Empty;
        var ordered = Valid(source, ranges);
        if (ordered.Count == 0)
        {
            return (source, []);
        }

        var builder = new System.Text.StringBuilder(source);
        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            builder.Remove(ordered[i].Offset, ordered[i].Length);
            builder.Insert(ordered[i].Offset, insert);
        }

        var carets = new List<TextMatch>(ordered.Count);
        var delta = 0;
        foreach (var range in ordered)
        {
            carets.Add(new TextMatch(range.Offset + delta + insert.Length, 0));
            delta += insert.Length - range.Length;
        }

        return (builder.ToString(), carets);
    }

    /// <summary>
    /// 退格/删除：选区整段删掉；零长度光标则吃前一个（<paramref name="forward"/> 为真时吃后一个）字符。
    /// </summary>
    public static (string Text, IReadOnlyList<TextMatch> Carets) ApplyDelete(
        string? text,
        IReadOnlyList<TextMatch> ranges,
        bool forward = false)
    {
        var source = text ?? string.Empty;
        var targets = new List<TextMatch>(ranges.Count);
        foreach (var range in ranges)
        {
            if (range.Length > 0)
            {
                targets.Add(range);
                continue;
            }

            var offset = forward ? range.Offset : range.Offset - 1;
            if (offset < 0 || offset >= source.Length)
            {
                continue;
            }

            targets.Add(new TextMatch(offset, 1));
        }

        return ApplyReplace(source, targets, string.Empty);
    }

    private string? Pattern(string? text)
    {
        var first = _ranges[0];
        if (string.IsNullOrEmpty(text) || first.Length <= 0 || first.End > text.Length)
        {
            return null;
        }

        return text.Substring(first.Offset, first.Length);
    }

    private bool Contains(TextMatch candidate) =>
        _ranges.Any(range => range.Offset == candidate.Offset && range.Length == candidate.Length);

    /// <summary>丢掉越界或互相重叠的区间并按偏移升序排列：重叠会让同一段被删两次。</summary>
    private static List<TextMatch> Valid(string text, IReadOnlyList<TextMatch> ranges)
    {
        var ordered = new List<TextMatch>(ranges.Count);
        foreach (var range in ranges.OrderBy(range => range.Offset))
        {
            if (range.Offset < 0 || range.Length < 0 || range.End > text.Length)
            {
                continue;
            }

            if (ordered.Count > 0 && range.Offset < ordered[^1].End)
            {
                continue;
            }

            ordered.Add(range);
        }

        return ordered;
    }
}
