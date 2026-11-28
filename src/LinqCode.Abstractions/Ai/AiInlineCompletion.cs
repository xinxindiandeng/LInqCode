namespace LinqCode.Abstractions.Ai;

/// <summary>
/// 光标处的内联补全端口：只返回一段“插在光标处”的文本，不碰文档、不建编辑提案。
/// </summary>
/// <remarks>
/// 与 <see cref="IAiAssistant.ProposeEditAsync"/> 分开：补全是高频、短输出、可随手丢弃的操作，
/// 走整篇 diff 会为了一个词把整份脚本算两遍；接受与否由编辑器决定（Tab 插入、Esc 丢弃）。
/// </remarks>
public interface IAiInlineCompletion
{
    /// <summary>
    /// 按光标前文与少量后文请求补全。未配置 AI、超时或没有可用建议时返回 <c>null</c>，
    /// 不抛异常——补全失败不能打断输入。
    /// </summary>
    Task<string?> CompleteAsync(
        AiInlineCompletionRequest request,
        CancellationToken cancellationToken);
}

/// <summary>补全请求：整篇脚本 + 光标偏移（0 基，编辑器文档坐标）。</summary>
public sealed record AiInlineCompletionRequest(string Script, int CaretOffset);
