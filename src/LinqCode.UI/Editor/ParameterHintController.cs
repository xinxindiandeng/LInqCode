using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Editor;

/// <summary>
/// 方法调用参数提示（Signature Help）：光标在实参列表里时，在插入符下方显示签名并高亮当前形参。
/// </summary>
/// <remarks>
/// 【和补全弹窗的关系】两者回答不同问题——补全说"这里能写哪些名字"，参数提示说"这里要什么类型"。
/// 同一次输入里它们都有用，但两只浮层叠在一起会互相遮挡，所以补全打开时让位给补全。
/// <para>
/// 【重载切换】<c>↑/↓</c> 在候选签名之间移动，默认选中服务端判断的"最匹配"那条。
/// 之所以要切换：像 <c>string.Join</c> 这类有 6 条重载的 API，一次列全虽然能看，
/// 但"我想确认第 2 条到底收几个参数"需要逐条对照，切换能把选中项钉住、其余灰化，读起来快得多。
/// 切换只改显示，不移动插入符，也不改变正在填的实参（那是代码文本决定的）。
/// </para>
/// 【定位】用 <see cref="VisualYPosition.LineBottom"/> 取插入符所在行底下沿，
/// 浮层不跟着滚动（<see cref="Popup"/> 相对 TextView 固定），因此滚动时统一收起，避免悬在错位置。
/// </remarks>
internal sealed partial class ParameterHintController
{
    private readonly TextEditor _editor;
    private readonly Func<int, CancellationToken, Task<SignatureHelp>> _fetch;
    private readonly Action? _changed;

    private CancellationTokenSource? _cts;
    private Popup? _popup;
    private SignatureHelp? _help;
    private int _offset;

    /// <param name="editor">目标编辑器。</param>
    /// <param name="fetch">取参数提示的回调（由编辑器注入，内部转调语义服务）。</param>
    /// <param name="changed">
    /// 显示状态变化后的通知：编辑器据此同步"编辑器内的实参区间高亮"。
    /// 用回调而不是让编辑器轮询，是因为收起有多条路径（Esc、滚动、补全抢位、取不到结果），
    /// 轮询一定会漏掉其中一条，表现就是浮层没了而代码里还留着一块底色。
    /// </param>
    public ParameterHintController(
        TextEditor editor,
        Func<int, CancellationToken, Task<SignatureHelp>> fetch,
        Action? changed = null)
    {
        _editor = editor;
        _fetch = fetch;
        _changed = changed;
    }

    public bool IsOpen => _popup is { IsOpen: true };

    /// <summary>当前正在填的实参区间（用户文档坐标）；未显示时为空。</summary>
    public SourceRange ActiveArgument => _help?.ActiveArgument ?? SourceRange.Empty;

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
