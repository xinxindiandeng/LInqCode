namespace LinqCode.Runtime.Semantic.Completion;

/// <summary>补全前缀匹配与排序权重（借鉴 dnSpy 的 <c>CompletionItemFilter</c> 思路，规则收敛成"命中即可见"）。</summary>
/// <remarks>
/// 【关键取舍】不做子序列模糊匹配（输入 <c>wln</c> 命中 <c>WriteLine</c>）。
/// 原因是 AvalonEdit 的 <c>CompletionList</c> 自带按子串过滤：服务端若返回"子串都不含"的候选，
/// 弹窗一打字就会被前端过滤掉，表现为"候选闪一下就消失"。所以只产出**一定包含前缀子串**的候选，
/// 让服务端排序与前端过滤用同一套可见性规则；命中位置只用来加权（词首 &gt; 词中）。
/// </remarks>
public static class CompletionMatcher
{
    public const int RankExact = 0;
    public const int RankPrefix = 1;
    public const int RankWordStart = 2;
    public const int RankSubstring = 3;
    public const int RankNone = 4;

    /// <summary>判断候选是否可见；可见时给出排序权重与命中位置（供界面加粗）。</summary>
    public static bool TryMatch(string name, string prefix, out int rank, out int index)
    {
        rank = RankNone;
        index = -1;
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        if (prefix.Length == 0)
        {
            rank = RankExact;
            index = 0;
            return true;
        }

        if (name.Length < prefix.Length)
        {
            return false;
        }

        if (name.StartsWith(prefix, StringComparison.Ordinal))
        {
            rank = name.Length == prefix.Length ? RankExact : RankPrefix;
            index = 0;
            return true;
        }

        if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            rank = RankPrefix;
            index = 0;
            return true;
        }

        var substring = name.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (substring < 0)
        {
            return false;
        }

        rank = IsWordStart(name, substring) ? RankWordStart : RankSubstring;
        index = substring;
        return true;
    }

    /// <summary>命中位置是否在"词首"：单词开头、下划线后、或驼峰的大写字母处。</summary>
    private static bool IsWordStart(string name, int index)
    {
        if (index == 0)
        {
            return true;
        }

        var previous = name[index - 1];
        if (!char.IsLetterOrDigit(previous) || previous == '_')
        {
            return true;
        }

        return char.IsUpper(name[index]) && char.IsLower(previous);
    }
}
