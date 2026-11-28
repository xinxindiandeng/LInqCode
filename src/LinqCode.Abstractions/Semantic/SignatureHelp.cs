namespace LinqCode.Abstractions.Semantic;

/// <summary>
/// 一个形参的展示信息（方法调用参数提示用）。
/// </summary>
/// <param name="Label">完整写法，如 <c>params object[] args</c>、<c>int count = 0</c>。</param>
/// <param name="TypeName">类型名，单独拆出来是为了让界面只**高亮类型**而不染色整段。</param>
/// <param name="Name">形参名。</param>
/// <param name="Documentation">XML 文档注释里的 <c>&lt;param&gt;</c> 内容。</param>
/// <param name="IsOptional">是否有默认值。</param>
/// <param name="IsParams">是否是 <c>params</c> 数组（可吃任意多个实参）。</param>
public sealed record ParameterHint(
    string Label,
    string TypeName,
    string Name,
    string? Documentation = null,
    bool IsOptional = false,
    bool IsParams = false);

/// <summary>一条候选签名；重载各占一条。</summary>
/// <param name="Signature">整条签名文本，如 <c>Concat(IEnumerable&lt;string&gt; first, params string[] rest)</c>。</param>
/// <param name="Documentation">方法摘要。</param>
/// <param name="Parameters">形参列表。</param>
/// <param name="ActiveParameter">当前正在填的形参下标；-1 表示无法判断。</param>
public sealed record SignatureHint(
    string Signature,
    string? Documentation,
    IReadOnlyList<ParameterHint> Parameters,
    int ActiveParameter);

/// <summary>
/// 方法调用参数提示（Signature Help）：光标落在实参列表里时，告诉用户"这个位置要填什么"。
/// </summary>
/// <param name="Signatures">候选签名；重载按"已解析的优先、参数少的优先"排列。</param>
/// <param name="ActiveSignature">最可能匹配的那条下标。</param>
/// <param name="ActiveArgument">
/// 光标所在实参在**用户文档**里的区间，编辑器据此在代码里圈出"当前正在填的那一个"。
/// 光标停在逗号之后、还没写实参时为 <see cref="SourceRange.Empty"/>——此时圈任何东西都会误导。
/// </param>
public sealed record SignatureHelp(
    IReadOnlyList<SignatureHint> Signatures,
    int ActiveSignature = 0,
    SourceRange ActiveArgument = default)
{
    public static SignatureHelp Empty { get; } = new(Array.Empty<SignatureHint>());

    public bool IsEmpty => Signatures.Count == 0;

    /// <summary>
    /// 按"相对默认项的偏移"取实际选中的签名下标（用户在浮层里用 ↑/↓ 走位）。
    /// </summary>
    /// <remarks>
    /// 支持负数与越界的偏移并绕回：<c>↑</c> 从第一条继续往上就是最后一条，<c>↓</c> 越过末条回到第一条。
    /// 不用 <c>Math.Clamp</c> 是因为那会把"多按了几下"变成"卡在末尾不动"，
    /// 用户会以为键盘失灵。
    /// </remarks>
    public int IndexAtOffset(int offset)
    {
        var count = Signatures.Count;
        if (count == 0)
        {
            return 0;
        }

        var index = (Math.Clamp(ActiveSignature, 0, count - 1) + offset) % count;
        return index < 0 ? index + count : index;
    }
}
