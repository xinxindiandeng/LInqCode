namespace LinqCode.Abstractions.Semantic;

/// <summary>
/// 查询源码里的一段区间（相对用户文档的偏移，不是生成代码的偏移）。
/// </summary>
/// <param name="Start">起始偏移。</param>
/// <param name="Length">长度；0 表示"位置已知但没有范围"，界面不应据此画高亮。</param>
/// <remarks>
/// 【为什么不用 Roslyn 的 <c>TextSpan</c>】UI 层不引用 Roslyn 程序集（架构测试会拦），
/// 而且这里的偏移已经被服务层换算回用户文档坐标——两者语义不同，套用同名类型最容易把
/// "生成代码偏移"和"文档偏移"混在一起，那类 bug 表现为"高亮整体偏几行"，很难看出来源。
/// </remarks>
public readonly record struct SourceRange(int Start, int Length)
{
    /// <summary>空区间：没有可高亮的内容。</summary>
    public static SourceRange Empty { get; } = new(0, 0);

    public bool IsEmpty => Length <= 0;

    public int End => Start + Length;
}
