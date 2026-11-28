namespace LinqCode.Core.Text;

/// <summary>
/// 括号配对：找光标处括号的另一半。
/// 和 <see cref="BraceFoldScanner"/> 一样跳过字符串、字符与注释里的括号，避免把 <c>"("</c> 当成代码。
/// </summary>
public static class BracketMatcher
{
    private const string Openers = "([{";
    private const string Closers = ")]}";

    /// <summary>
    /// 返回与光标处（光标下没有时用光标前一个字符）括号配对的偏移；没有括号或配不上时返回 -1。
    /// </summary>
    public static int FindMatch(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);

        caret = Math.Clamp(caret, 0, text.Length);
        var index = -1;
        if (caret < text.Length && IsBracket(text[caret]))
        {
            index = caret;
        }
        else if (caret > 0 && IsBracket(text[caret - 1]))
        {
            index = caret - 1;
        }

        if (index < 0)
        {
            return -1;
        }

        var pairs = new int[text.Length];
        Array.Fill(pairs, -1);
        var stack = new Stack<(char Bracket, int Offset)>();

        var inString = false;
        var inCharacter = false;
        var inLineComment = false;
        var inBlockComment = false;
        var escaped = false;

        for (var position = 0; position < text.Length; position++)
        {
            var current = text[position];
            var next = position + 1 < text.Length ? text[position + 1] : '\0';

            if (inLineComment)
            {
                if (current is '\r' or '\n')
                {
                    inLineComment = false;
                }

                continue;
            }

            if (inBlockComment)
            {
                if (current == '*' && next == '/')
                {
                    inBlockComment = false;
                    position++;
                }

                continue;
            }

            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (current == '\\')
                {
                    escaped = true;
                }
                else if (current == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (inCharacter)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (current == '\\')
                {
                    escaped = true;
                }
                else if (current == '\'')
                {
                    inCharacter = false;
                }

                continue;
            }

            switch (current)
            {
                case '/' when next == '/':
                    inLineComment = true;
                    position++;
                    break;
                case '/' when next == '*':
                    inBlockComment = true;
                    position++;
                    break;
                case '"':
                    inString = true;
                    break;
                case '\'':
                    inCharacter = true;
                    break;
                default:
                    if (Openers.Contains(current))
                    {
                        stack.Push((current, position));
                        break;
                    }

                    if (!Closers.Contains(current) || stack.Count == 0)
                    {
                        break;
                    }

                    if (Openers.IndexOf(stack.Peek().Bracket) == Closers.IndexOf(current))
                    {
                        var start = stack.Pop().Offset;
                        pairs[start] = position;
                        pairs[position] = start;
                    }

                    break;
            }
        }

        return pairs[index];
    }

    private static bool IsBracket(char value) => Openers.Contains(value) || Closers.Contains(value);
}
