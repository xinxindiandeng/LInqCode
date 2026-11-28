namespace LinqCode.UI.Editor;

/// <summary>
/// 轻量词法扫描：判断某个偏移是否落在注释/字符串里，用于决定"打字是否自动弹补全"。
/// </summary>
/// <remarks>
/// 【关键取舍】不为了这个判断去问 Roslyn：自动补全要在**每次敲字母**时触发，
/// 每次都建一次编译不划算；而这里只是"别在注释里弹窗"的启发式，扫一遍字符（几十万字符 &lt; 1 ms）就够。
/// 语义服务自己还会用语法树再判一次（那才是权威结论），所以这里可以保守：
/// 判错了最多是少弹一次（Ctrl+Space 仍然可用），不会把候选弹到不该弹的地方。
/// 插值字符串的 <c>{}</c> 孔洞按"代码"处理（孔洞里可以正常补全）；
/// 已知不覆盖：原始字符串里超过 3 个引号的分隔符、孔洞里再嵌插值字符串。
/// </remarks>
public static class CodeContextScanner
{
    internal enum ScanState
    {
        Code,
        LineComment,
        BlockComment,
        String,
        VerbatimString,
        RawString,
        Char,
        InterpolatedString,
        Hole,
    }

    public static bool IsInCommentOrString(string text, int offset)
    {
        if (string.IsNullOrEmpty(text) || offset <= 0)
        {
            return false;
        }

        var scanner = new Scanner();
        scanner.Scan(text, 0, Math.Clamp(offset, 0, text.Length));
        return scanner.IsInCommentOrString;
    }

    /// <summary>某一行的起始扫描状态；索引用它避免每次鼠标移动都从头扫整篇文本。</summary>
    internal sealed record Checkpoint(ScanState State, int RawQuotes, int HoleDepth, ScanState[] Returns);

    internal struct Scanner
    {
        public Scanner()
        {
            State = ScanState.Code;
            RawQuotes = 0;
            HoleDepth = 0;
            Returns = new Stack<ScanState>();
        }

        public ScanState State;
        public int RawQuotes;
        public int HoleDepth;
        public Stack<ScanState> Returns;

        public static Scanner From(Checkpoint checkpoint)
        {
            var scanner = new Scanner
            {
                State = checkpoint.State,
                RawQuotes = checkpoint.RawQuotes,
                HoleDepth = checkpoint.HoleDepth,
            };
            for (var index = checkpoint.Returns.Length - 1; index >= 0; index--)
            {
                scanner.Returns.Push(checkpoint.Returns[index]);
            }

            return scanner;
        }

        public readonly Checkpoint ToCheckpoint() =>
            new(State, RawQuotes, HoleDepth, Returns.ToArray());

        public readonly bool IsInCommentOrString => State is ScanState.LineComment or ScanState.BlockComment
            or ScanState.String or ScanState.VerbatimString or ScanState.RawString
            or ScanState.Char or ScanState.InterpolatedString;

        public void Scan(string text, int start, int limit)
        {
            var index = start;
            while (index < limit)
            {
                var current = text[index];
                var next = index + 1 < text.Length ? text[index + 1] : '\0';

                switch (State)
                {
                    case ScanState.Code:
                    case ScanState.Hole:
                        if (State == ScanState.Hole)
                        {
                            // 孔洞里先处理花括号，回到插值字符串正文。
                            if (current == '{')
                            {
                                HoleDepth++;
                                index++;
                                break;
                            }

                            if (current == '}')
                            {
                                HoleDepth--;
                                if (HoleDepth <= 0)
                                {
                                    State = ScanState.InterpolatedString;
                                }

                                index++;
                                break;
                            }
                        }

                        if (current == '/' && next == '/')
                        {
                            Returns.Push(State);
                            State = ScanState.LineComment;
                            index += 2;
                        }
                        else if (current == '/' && next == '*')
                        {
                            Returns.Push(State);
                            State = ScanState.BlockComment;
                            index += 2;
                        }
                        else if (current == '$' && next == '@' && index + 2 < text.Length && text[index + 2] == '"')
                        {
                            Returns.Push(State);
                            State = ScanState.VerbatimString;
                            index += 3;
                        }
                        else if (current == '$' && next == '"')
                        {
                            Returns.Push(State);
                            State = ScanState.InterpolatedString;
                            index += 2;
                        }
                        else if (current == '@' && next == '"')
                        {
                            Returns.Push(State);
                            State = ScanState.VerbatimString;
                            index += 2;
                        }
                        else if (current == '"' && CountQuotes(text, index) >= 3)
                        {
                            Returns.Push(State);
                            RawQuotes = CountQuotes(text, index);
                            State = ScanState.RawString;
                            index += RawQuotes;
                        }
                        else if (current == '"')
                        {
                            Returns.Push(State);
                            State = ScanState.String;
                            index++;
                        }
                        else if (current == '\'')
                        {
                            Returns.Push(State);
                            State = ScanState.Char;
                            index++;
                        }
                        else
                        {
                            index++;
                        }

                        break;

                    case ScanState.InterpolatedString:
                        if (current == '{' && next == '{')
                        {
                            index += 2;
                        }
                        else if (current == '}' && next == '}')
                        {
                            index += 2;
                        }
                        else if (current == '{')
                        {
                            State = ScanState.Hole;
                            HoleDepth = 1;
                            index++;
                        }
                        else if (current == '\\')
                        {
                            index += 2;
                        }
                        else if (current == '"')
                        {
                            State = Returns.Count > 0 ? Returns.Pop() : ScanState.Code;
                            index++;
                        }
                        else
                        {
                            index++;
                        }

                        break;

                    case ScanState.LineComment:
                        if (current is '\n')
                        {
                            State = Returns.Count > 0 ? Returns.Pop() : ScanState.Code;
                        }

                        index++;
                        break;

                    case ScanState.BlockComment:
                        if (current == '*' && next == '/')
                        {
                            State = Returns.Count > 0 ? Returns.Pop() : ScanState.Code;
                            index += 2;
                        }
                        else
                        {
                            index++;
                        }

                        break;

                    case ScanState.String:
                        if (current == '\\')
                        {
                            index += 2;
                        }
                        else if (current == '"')
                        {
                            State = Returns.Count > 0 ? Returns.Pop() : ScanState.Code;
                            index++;
                        }
                        else if (current is '\n')
                        {
                            // 未闭合的字符串到行尾就断了，别让后面的整篇代码都被当成字符串。
                            State = Returns.Count > 0 ? Returns.Pop() : ScanState.Code;
                            index++;
                        }
                        else
                        {
                            index++;
                        }

                        break;

                    case ScanState.VerbatimString:
                        if (current == '"' && next == '"')
                        {
                            index += 2;
                        }
                        else if (current == '"')
                        {
                            State = Returns.Count > 0 ? Returns.Pop() : ScanState.Code;
                            index++;
                        }
                        else
                        {
                            index++;
                        }

                        break;

                    case ScanState.RawString:
                        if (current == '"' && CountQuotes(text, index) >= RawQuotes)
                        {
                            State = Returns.Count > 0 ? Returns.Pop() : ScanState.Code;
                            index += RawQuotes;
                        }
                        else
                        {
                            index++;
                        }

                        break;

                    case ScanState.Char:
                        if (current == '\\')
                        {
                            index += 2;
                        }
                        else if (current == '\'' || current is '\n')
                        {
                            State = Returns.Count > 0 ? Returns.Pop() : ScanState.Code;
                            index++;
                        }
                        else
                        {
                            index++;
                        }

                        break;
                }
            }
        }

        private static int CountQuotes(string text, int index)
        {
            var count = 0;
            while (index + count < text.Length && text[index + count] == '"')
            {
                count++;
            }

            return count;
        }
    }
}
