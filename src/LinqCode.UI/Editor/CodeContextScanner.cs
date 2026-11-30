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
public static partial class CodeContextScanner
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
}
