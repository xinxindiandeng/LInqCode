namespace LinqCode.UI.Editor;

public static partial class CodeContextScanner
{
    // 扫描器：逐字符状态机（注释 / 字符串 / 原始字符串洞 / 插值洞）。状态与洞深度必须一起推进，改一处就要看整段。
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
