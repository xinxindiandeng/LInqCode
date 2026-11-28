namespace LinqCode.Core.Text;

/// <summary>输入一个开括号/闭括号时编辑器的动作。</summary>
public enum AutoCloseAction
{
    /// <summary>不处理，交给编辑器按普通字符插入。</summary>
    None,

    /// <summary>同时插入配对的闭括号，光标停在两者之间。</summary>
    InsertClosing,

    /// <summary>右侧已经是同一个闭括号：只把光标跳过它，不重复插入。</summary>
    SkipOver,
}

/// <summary>自动闭合括号的纯决策：不碰编辑器、不碰 UI，两个前端各自执行结果。</summary>
/// <remarks>
/// 只处理 <c>()[]{}</c> 三对，不处理引号：<c>'</c> 在英文撇号（it's）和泛型 <c>&lt;&gt;</c> 上
/// 误判率太高，宁可让用户自己敲。这是有意的简化（ponytail: 引号自动闭合需要语法上下文）。
/// </remarks>
public static class AutoClosingBrackets
{
    private static readonly Dictionary<char, char> Pairs = new()
    {
        ['('] = ')',
        ['['] = ']',
        ['{'] = '}',
    };

    private static readonly HashSet<char> Closings = [.. Pairs.Values];

    /// <summary>
    /// 决定本次输入该如何处理。
    /// </summary>
    /// <param name="text">当前全文（不含本次输入）。</param>
    /// <param name="caretOffset">本次输入落点（0 基）。</param>
    /// <param name="typed">本次输入的文本；多字符输入一律不处理。</param>
    /// <param name="closing">需要插入/跳过的闭括号；<see cref="AutoCloseAction.None"/> 时为空。</param>
    public static AutoCloseAction Decide(string text, int caretOffset, string typed, out char closing)
    {
        closing = '\0';
        if (text is null || typed.Length != 1 || caretOffset < 0 || caretOffset > text.Length)
        {
            return AutoCloseAction.None;
        }

        var ch = typed[0];
        var next = caretOffset < text.Length ? text[caretOffset] : '\0';

        if (Pairs.TryGetValue(ch, out var pair))
        {
            // 紧跟着字母/数字时不补：在已有标识符前打括号，用户要的是包住它而不是 ()foo。
            if (char.IsLetterOrDigit(next) || next == '_')
            {
                return AutoCloseAction.None;
            }

            closing = pair;
            return AutoCloseAction.InsertClosing;
        }

        if (Closings.Contains(ch) && next == ch)
        {
            closing = ch;
            return AutoCloseAction.SkipOver;
        }

        return AutoCloseAction.None;
    }
}
