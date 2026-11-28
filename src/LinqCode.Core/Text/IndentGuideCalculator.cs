namespace LinqCode.Core.Text;

/// <summary>
/// 缩进参考线的纯计算：给定一行文本与制表符宽度，返回该画竖线的文档列号（1 基）。
/// </summary>
/// <remarks>
/// 只算「这一行缩进到第几层」，横向像素由各前端的编辑器换算（WPF 与 AvaloniaEdit 的
/// 坐标 API 不同，共用渲染代码反而会把两边都写死）。制表符按下一个制表位展开，
/// 保证 <c>\t</c> 与等宽空格画在同一条线上。
/// <para>
/// 【为什么有两个入口】<see cref="Compute(string, int)"/> 是给调用方便利的字符串版（也是单测用的口径）；
/// 渲染热路径上它不合适 —— 每帧每行都要<b>新分配</b>一个 List 与一整行字符串，滚一次几百次分配。
/// <see cref="ComputeIndent(int, ReadOnlySpan{char}, bool, Span{int})"/> 由调用方给缓冲区、
/// 只传行首空白，全程零分配。
/// </para>
/// </remarks>
public static class IndentGuideCalculator
{
    /// <summary>一行最多画多少条参考线：再深的缩进已经看不清，也会把栈上的缓冲区用光。</summary>
    public const int MaxGuides = 32;

    /// <summary>
    /// 返回参考线应落的文档列号（1 基）；纯空白行与无缩进行返回空。
    /// </summary>
    /// <param name="line">不含换行符的单行文本。</param>
    /// <param name="tabSize">一级缩进的空格数，超出 1..8 会被夹取。</param>
    public static IReadOnlyList<int> Compute(string line, int tabSize)
    {
        if (string.IsNullOrEmpty(line))
        {
            return [];
        }

        Span<int> buffer = stackalloc int[MaxGuides];
        var indent = LeadingWhitespace(line);
        var count = ComputeIndent(tabSize, indent, indent.Length < line.Length, buffer);
        if (count == 0)
        {
            return [];
        }

        var guides = new int[count];
        buffer[..count].CopyTo(guides);
        return guides;
    }

    /// <summary>
    /// 零分配版本：把参考线列号写进 <paramref name="destination"/>，返回写入条数。
    /// </summary>
    /// <param name="tabSize">一级缩进的空格数，超出 1..8 会被夹取。</param>
    /// <param name="leadingWhitespace">
    /// 行首的连续空白（空格与制表符）。调用方应只传这一段 —— 正常代码行的缩进只有几个字符，
    /// 不必为「这一行有多长」付代价。
    /// </param>
    /// <param name="lineHasContent">
    /// 这一行在空白之后还有内容吗。整行都是空白时**不画**参考线，
    /// 否则滚动区的空行会变成一片竖线森林。
    /// </param>
    /// <param name="destination">写入目标；长度不足时按 <see cref="MaxGuides"/> 截断。</param>
    public static int ComputeIndent(
        int tabSize,
        ReadOnlySpan<char> leadingWhitespace,
        bool lineHasContent,
        Span<int> destination)
    {
        if (!lineHasContent || leadingWhitespace.IsEmpty || destination.IsEmpty)
        {
            return 0;
        }

        tabSize = Math.Clamp(tabSize, 1, 8);
        var limit = Math.Min(destination.Length, MaxGuides);
        var count = 0;
        var width = 0;

        for (var index = 0; index < leadingWhitespace.Length; index++)
        {
            var ch = leadingWhitespace[index];
            if (ch == '\t')
            {
                width += tabSize - (width % tabSize);
            }
            else if (ch == ' ')
            {
                width++;
            }
            else
            {
                // 调用方理应只给空白：真混进别的字符就到此为止，别把列号算歪。
                break;
            }

            // +2：列号是 1 基，且这一竖线落在「刚吃掉的那个缩进字符之后」。
            if (width > 0 && width % tabSize == 0 && count < limit)
            {
                destination[count++] = index + 2;
            }
        }

        return count;
    }

    /// <summary>行首连续空白（空格 / 制表符）的切片。</summary>
    private static ReadOnlySpan<char> LeadingWhitespace(string line)
    {
        var index = 0;
        while (index < line.Length && line[index] is ' ' or '\t')
        {
            index++;
        }

        return line.AsSpan(0, index);
    }
}
