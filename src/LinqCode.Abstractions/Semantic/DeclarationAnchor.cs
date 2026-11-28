namespace LinqCode.Abstractions.Semantic;

/// <summary>
/// 声明骨架里"可以点进去"的一段文字：一个成员声明行、一个嵌套类型行，或聚焦某个成员时的类型头。
/// </summary>
/// <remarks>
/// 【为什么要有锚点，而不是让 UI 自己正则找行】声明骨架是拼出来的文本，UI 只能看到字符；
/// "这一行对应哪个符号"只有生成骨架的那一层知道（它手里有 <c>ISymbol</c>）。
/// 所以由生成方把"><b>哪一段字符 ↔ 哪个符号</b>"一并交出来，UI 只负责命中测试与着色，不猜语法。
/// <para>
/// 【为什么键是字符串而不是符号对象】<see cref="LinqCode.Abstractions"/> 不引用 Roslyn，符号对象过不了这道边界；
/// 而文档注释 ID（<c>M:System.String.Trim(System.Char[])</c>）本来就是"可序列化的符号标识"，
/// 既能跨层传递，也能在 UI 侧当作导航栈的比较键。
/// </para>
/// </remarks>
/// <param name="Start">在 <see cref="DefinitionResult.Declaration"/> 中的起始偏移（含缩进后的首个字符）。</param>
/// <param name="Length">长度，不含行尾换行符。</param>
/// <param name="Key">重新解析该符号用的键（Roslyn 文档注释 ID）；空字符串表示"不可跳转"。</param>
/// <param name="Title">目标符号的全名，如 <c>System.String.Trim</c>。</param>
/// <param name="Hint">悬停时显示的提示文案，如 <c>查看 Trim(char[])</c>。</param>
public sealed record DeclarationAnchor(int Start, int Length, string Key, string Title, string Hint)
{
    /// <summary>区间的右开边界。</summary>
    public int End => Start + Length;

    /// <summary>偏移是否落在本锚点内；右边界取开区间，避免两个相邻锚点在换行处同时命中。</summary>
    public bool Contains(int offset) => offset >= Start && offset < End;
}
