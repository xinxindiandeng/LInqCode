namespace LinqCode.Abstractions.Semantic;

/// <summary>符号定义的来源。</summary>
public enum DefinitionKind
{
    /// <summary>当前位置没有可查看的定义。</summary>
    None,

    /// <summary>定义在当前查询里，编辑器可以直接跳过去。</summary>
    Source,

    /// <summary>定义在引用的程序集里（无源码），只能给出声明骨架。</summary>
    Metadata,
}

/// <summary>
/// "转到定义"的结果。
/// </summary>
/// <param name="Kind">来源；<see cref="DefinitionKind.Source"/> 时用 <paramref name="Range"/> 跳转。</param>
/// <param name="Title">标题（全名），如 <c>System.String</c>、<c>System.String.Trim(char[])</c>。</param>
/// <param name="Declaration">
/// 声明骨架文本（多行 C#）。<see cref="DefinitionKind.Source"/> 时为空——源码就在编辑器里，
/// 再拼一份文本只会和真实代码不一致。
/// </param>
/// <param name="Range">源码位置（用户文档坐标），仅 <see cref="DefinitionKind.Source"/> 有意义。</param>
/// <param name="AssemblyName">定义所在的程序集名；源码符号为 null。</param>
/// <param name="Documentation">XML 摘要（可能为空——元数据程序集通常不带文档）。</param>
/// <param name="IsTrimmed">成员过多时骨架被截断（界面据此提示"还有更多成员"）。</param>
public sealed record DefinitionResult(
    DefinitionKind Kind,
    string Title,
    string Declaration = "",
    SourceRange Range = default,
    string? AssemblyName = null,
    string? Documentation = null,
    bool IsTrimmed = false)
{
    public static DefinitionResult None { get; } = new(DefinitionKind.None, string.Empty);

    public bool IsEmpty => Kind == DefinitionKind.None;

    /// <summary>
    /// 声明骨架里可点击的片段（成员行 / 嵌套类型行 / 聚焦成员时的类型头）。
    /// </summary>
    /// <remarks>
    /// 默认空表——源码符号不需要它（编辑器直接跳），元数据骨架才有。
    /// 用 <c>init</c> 而不是位置参数：调用点大多是 <c>new DefinitionResult(...)</c> 后顺手补一句，
    /// 塞进位置参数会让本来就在长的构造签名再长一截，且只对一种 Kind 有意义。
    /// </remarks>
    public IReadOnlyList<DeclarationAnchor> Anchors { get; init; } = Array.Empty<DeclarationAnchor>();

    /// <summary>是否有可点击的片段（UI 据此决定要不要提示"成员可点击"）。</summary>
    public bool HasAnchors => Anchors.Count > 0;

    /// <summary>
    /// 取落在 <paramref name="offset"/> 处的锚点；没有则返回 null。
    /// </summary>
    /// <remarks>
    /// 【为什么是线性查找】成员数上限 220，命中测试只发生在鼠标移动时，线性扫一遍远快于建索引；
    /// 建索引还要在 Declaration 更新时同步失效，反而多一个出错面。
    /// </remarks>
    public DeclarationAnchor? AnchorAt(int offset)
    {
        if (offset < 0)
        {
            return null;
        }

        foreach (var anchor in Anchors)
        {
            if (anchor.Contains(offset))
            {
                return anchor;
            }
        }

        return null;
    }
}
