namespace LinqCode.Abstractions.Semantic;

/// <summary>补全的触发方式，决定"要不要按上下文的目标类型重排候选"。</summary>
/// <remarks>
/// 【为什么区分两种模式】打字触发的自动补全不能按目标类型重排：用户边打边看，
/// 列表顺序一抖，之前记住的位置就废了；而 Ctrl+Space 是"我明确要你帮我判断这里该填什么"，
/// 此时把类型匹配的候选提到最前才是帮忙。
/// </remarks>
public enum CompletionMode
{
    /// <summary>打字触发的自动补全：只按上下文给候选，顺序稳定。</summary>
    Auto = 0,

    /// <summary>显式请求（Ctrl+Space）：把与目标类型兼容的候选排到最前。</summary>
    Context = 1,
}
