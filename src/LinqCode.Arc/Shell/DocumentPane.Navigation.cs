using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Editor;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Layout;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    /// <summary>行列回填到文档的状态栏字段（纯展示状态，所以放在文档上也能被验收断言）。</summary>
    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        // 光标移动即代表用户在别处写代码，贴在旧位置的幽灵文本必须收掉。
        HideAiCompletion();
        if (_document is null)
        {
            return;
        }

        var caret = EditorBox.TextArea.Caret;
        _document.CaretText = Loc?.Format("Editor.Caret", caret.Line, caret.Column)
            ?? $"行 {caret.Line}，列 {caret.Column}";
        _semantics?.OnCaretMoved();
    }

    // ------------------------------------------------------------------ 语义动作
    // 菜单与快捷键都转给这一个 SemanticEditor；失败提示由它自己弹，面板不感知。

    public void ShowCompletion() => _semantics?.ShowCompletion();

    public Task GoToDefinitionAsync()
    {
        // 跳转前先记下当前位置：Alt+← 要能回到"跳之前看的那段代码"。
        _navigation.Push(EditorBox.CaretOffset);
        return _semantics?.GoToDefinitionAsync() ?? Task.CompletedTask;
    }

    /// <summary>Shift+F12：列出当前符号的引用；选中后跳过去（跳转由 SemanticEditor 内部完成）。</summary>
    public Task FindReferencesAsync() => _semantics?.FindReferencesAsync() ?? Task.CompletedTask;

    /// <summary>Ctrl+]：跳到与光标处括号配对的另一半。</summary>
    public void GoToMatchingBracket()
    {
        _navigation.Push(EditorBox.CaretOffset);
        _semantics?.GoToMatchingBracket();
    }

    /// <summary>F8：跳到下一个编译错误，末尾绕回第一个。</summary>
    public Task GoToNextErrorAsync() => _semantics?.GoToNextErrorAsync() ?? Task.CompletedTask;

    /// <summary>Shift+F8：跳到上一个编译错误，开头绕回最后一个。</summary>
    public Task GoToPreviousErrorAsync() => _semantics?.GoToPreviousErrorAsync() ?? Task.CompletedTask;

    /// <summary>Ctrl+Shift+M：列出光标所在类型的成员并跳转。</summary>
    public Task GoToMemberAsync() => _semantics?.GoToMemberAsync() ?? Task.CompletedTask;

    /// <summary>Ctrl+Shift+Down：跳到下一个成员。</summary>
    public Task GoToNextMemberAsync() => _semantics?.GoToNextMemberAsync() ?? Task.CompletedTask;

    /// <summary>Ctrl+Shift+Up：跳到上一个成员。</summary>
    public Task GoToPreviousMemberAsync() => _semantics?.GoToPreviousMemberAsync() ?? Task.CompletedTask;

    /// <summary>Alt+←：回到上一个导航落点；没有历史时什么都不做（与常见编辑器一致）。</summary>
    public bool NavigateBack() => NavigateTo(_navigation.Back(EditorBox.CaretOffset));

    /// <summary>Alt+→：重放刚回退过的落点。</summary>
    public bool NavigateForward() => NavigateTo(_navigation.Forward(EditorBox.CaretOffset));

    /// <summary>鼠标侧键：后退键回到上一处，前进键重放；与 Alt+←/→ 共用同一份位置历史。</summary>
    private void OnEditorPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var kind = e.GetCurrentPoint(EditorBox).Properties.PointerUpdateKind;
        if (kind is not (PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton2Pressed))
        {
            return;
        }

        // 吃掉按下事件：否则 AvaloniaEdit 会顺带把光标挪到指针处，导航落点立刻被覆盖。
        e.Handled = true;
        if (kind == PointerUpdateKind.XButton1Pressed)
        {
            NavigateBack();
        }
        else
        {
            NavigateForward();
        }
    }

    private bool NavigateTo(int? offset)
    {
        if (offset is not { } target)
        {
            return false;
        }

        var document = EditorBox.Document;
        var clamped = Math.Clamp(target, 0, document.TextLength);
        EditorBox.Select(clamped, 0);
        EditorBox.CaretOffset = clamped;
        if (document.LineCount > 0)
        {
            EditorBox.ScrollToLine(document.GetLineByOffset(clamped).LineNumber);
        }

        EditorBox.Focus();
        return true;
    }

    public Task ShowQuickInfoAsync() => _semantics?.ShowQuickInfoAsync() ?? Task.CompletedTask;

    public Task GoToRenameAsync() => _semantics?.RenameAsync() ?? Task.CompletedTask;

    /// <summary>Ctrl+.：列出光标处的代码修复并应用。</summary>
    public Task ShowCodeFixesAsync() => _semantics?.ShowCodeFixesAsync() ?? Task.CompletedTask;

    public Task FormatDocumentAsync() => _semantics?.FormatAsync() ?? Task.CompletedTask;

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    /// <summary>
    /// 按当前主题重建着色方案。
    /// </summary>
    /// <remarks>
    /// 两件事都要做，缺一不可：
    /// 一是换 <c>SyntaxHighlighting</c>（xshd 里的色值是构造期写死的，主题一变就得重新注入）；
    /// 二是显式重设 <see cref="TextElement.Foreground"/> 并让 TextView 重画——
    /// 默认前景色只在初始化时读一次，深色主题下普通标识符会仍然是近黑色。
    /// </remarks>
    private void ApplyHighlighting()
    {
        var dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;

        EditorBox.SyntaxHighlighting = EditorHighlighting.Create(dark);
        // 前景色优先取主题令牌；令牌缺失时退回与调色板一致的内置色，避免深色主题下文字仍是近黑色。
        EditorBox.Foreground = Avalonia.Application.Current is { } app
            && app.TryFindResource("EditorForegroundBrush", ActualThemeVariant, out var value)
            && value is IBrush brush
                ? brush
                : new SolidColorBrush(Color.Parse(dark ? "#FFE6E6E6" : "#FF1F1F1F"));
        EditorBox.TextArea.TextView.Redraw();
    }

}
