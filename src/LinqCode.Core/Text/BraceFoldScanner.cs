namespace LinqCode.Core.Text;

/// <summary>一对花括号形成的折叠区间：<see cref="Start"/> 指向 '{'，<see cref="End"/> 指向 '}' 之后。</summary>
public readonly record struct BraceFold(int Start, int End);

/// <summary>
/// 按花括号层级扫描折叠区间，忽略字符串、字符与注释中的括号。
/// WPF 与 Arc 两套编辑器各有一个极薄的适配层，扫描逻辑只留这一份。
/// </summary>
public static class BraceFoldScanner
{
    /// <summary>
    /// 扫描文本。只返回跨行的区间（同一行的花括号折起来没有意义）；
    /// <c>FirstErrorOffset</c> 是第一个多余 '}' 的位置，没有则为 -1。
    /// </summary>
    public static (IReadOnlyList<BraceFold> Folds, int FirstErrorOffset) Scan(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var folds = new List<BraceFold>();
        var stack = new Stack<(int Offset, int Line)>();
        var firstErrorOffset = -1;
        var line = 1;

        var inString = false;
        var inCharacter = false;
        var inLineComment = false;
        var inBlockComment = false;
        var escaped = false;

        for (var index = 0; index < text.Length; index++)
        {
            var current = text[index];
            var next = index + 1 < text.Length ? text[index + 1] : '\0';

            if (current == '\n')
            {
                line++;
            }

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
                    index++;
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
                    index++;
                    break;
                case '/' when next == '*':
                    inBlockComment = true;
                    index++;
                    break;
                case '"':
                    inString = true;
                    break;
                case '\'':
                    inCharacter = true;
                    break;
                case '{':
                    stack.Push((index, line));
                    break;
                case '}':
                    if (stack.Count == 0)
                    {
                        if (firstErrorOffset < 0)
                        {
                            firstErrorOffset = index;
                        }

                        break;
                    }

                    var start = stack.Pop();
                    if (line > start.Line)
                    {
                        folds.Add(new BraceFold(start.Offset, index + 1));
                    }

                    break;
            }
        }

        folds.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        return (folds, firstErrorOffset);
    }
}
