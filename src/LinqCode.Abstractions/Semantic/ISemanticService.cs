using LinqCode.Abstractions.Execution;

namespace LinqCode.Abstractions.Semantic;

/// <summary>编辑器语言服务契约。UI 不直接依赖 Roslyn 类型。</summary>
public interface ISemanticService
{
    Task<IReadOnlyList<DiagnosticInfo>> GetDiagnosticsAsync(DocumentSnapshot snapshot, CancellationToken cancellationToken);

    /// <summary>取补全候选；<paramref name="mode"/> 为 <see cref="CompletionMode.Context"/> 时按目标类型重排。</summary>
    Task<IReadOnlyList<CompletionItem>> GetCompletionsAsync(
        DocumentSnapshot snapshot,
        int caret,
        CancellationToken cancellationToken,
        CompletionMode mode = CompletionMode.Auto);

    Task<QuickInfoResult?> GetQuickInfoAsync(DocumentSnapshot snapshot, int position, CancellationToken cancellationToken);

    /// <summary>
    /// 取光标处符号的定义：当前文档里有的返回可跳转区间，元数据里的返回声明骨架。
    /// 没有可查看的定义时返回 <see cref="DefinitionResult.None"/>。
    /// </summary>
    Task<DefinitionResult> GetDefinitionAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken);

    /// <summary>
    /// 按 <see cref="DeclarationAnchor.Key"/> 重新取一份声明视图：声明窗口里点成员行时用。
    /// </summary>
    /// <remarks>
    /// 【为什么不在 UI 里缓存符号】符号对象跨不了 <see cref="LinqCode.Abstractions"/> 这道边界（UI 不引用 Roslyn），
    /// 而"点进去看这个成员"本质上是一次**语义查询**——成员是不是泛型构造的、有没有重载、
    /// 文档注释在哪，只有语义服务能回答。UI 传一个字符串进来，拿一份新的 <see cref="DefinitionResult"/> 回去。
    /// </remarks>
    /// <param name="snapshot">当前文档快照：在它所属的编译里解析（引用了哪些程序集决定了能否找到目标）。</param>
    /// <param name="declarationId">文档注释 ID；空串或解析不到时返回 <see cref="DefinitionResult.None"/>。</param>
    Task<DefinitionResult> DescribeDeclarationAsync(
        DocumentSnapshot snapshot,
        string declarationId,
        CancellationToken cancellationToken);

    /// <summary>
    /// 取方法调用的参数提示；<paramref name="caret"/> 不在实参列表里时返回 <see cref="SignatureHelp.Empty"/>。
    /// </summary>
    Task<SignatureHelp> GetSignatureHelpAsync(
        DocumentSnapshot snapshot,
        int caret,
        CancellationToken cancellationToken);

    Task<RenameResult> RenameAsync(DocumentSnapshot snapshot, int position, string newName, CancellationToken cancellationToken);

    /// <summary>
    /// 查找光标处符号在本脚本里的所有引用（不含定义本身），按偏移升序。
    /// 光标不在可解析的符号上时返回空列表。
    /// </summary>
    Task<IReadOnlyList<SourceRange>> FindReferencesAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken);

    /// <summary>
    /// 列出光标所在类型（光标不在类型里时取脚本里第一个用户类型）的成员，按声明位置升序。
    /// 类型不在用户代码里或没有成员时返回空列表。
    /// </summary>
    Task<IReadOnlyList<TypeMemberInfo>> GetMembersAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TextEdit>> FormatAsync(DocumentSnapshot snapshot, CancellationToken cancellationToken);

    /// <summary>
    /// 取光标处诊断可用的代码修复。只做能保证语义正确的两类：未解析名字换全限定名、删除未使用的局部变量。
    /// 光标处没有可修复的诊断时返回空列表。
    /// </summary>
    Task<IReadOnlyList<CodeFixInfo>> GetCodeFixesAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken);
}
