using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    /// <summary>
    /// 转到定义（F12 / Ctrl+点击）：当前查询里的符号跳过去并选中；引用程序集里的符号弹出声明窗口。
    /// </summary>
    /// <remarks>
    /// 【为什么两种情况差别这么大】源码能跳就跳——让用户看到真实的那份代码，比另开一个"展示用"的副本更可信；
    /// 元数据没有源码可跳，只能生成声明骨架。把两者做成同一个动作，用户按 F12 时不必先想"这个有没有源码"。
    /// </remarks>
    public async Task GoToDefinitionAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        // 跳转是"我要离开这里"的信号：两只浮层留在原地只会挡住目标位置。
        _completion.Close();
        _parameterHint.Hide();
        ClearNavigationAffordance();

        var snapshot = Snapshot;
        DefinitionResult result;
        try
        {
            result = await service.GetDefinitionAsync(snapshot, EditorBox.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 语言服务出错不能影响输入；这里也不弹提示，避免打断正在打字的人。
            return;
        }

        if (result.IsEmpty)
        {
            return;
        }

        if (result.Kind == DefinitionKind.Source)
        {
            GoToSpan(result.Range);
            return;
        }

        // 声明窗口里的"再往下看一层"沿用同一个快照：锚点键是在这份编译里生成的，
        // 换一份编译去解析没有意义（引用集合不同，可能根本找不到那个符号）。
        var dialog = new DeclarationDialog(
            result,
            (declarationId, token) => service.DescribeDeclarationAsync(snapshot, declarationId, token))
        {
            Owner = Window.GetWindow(this),
        };

        dialog.ShowDialog();
    }

    /// <summary>Alt+←：回到上一个导航落点；没有历史时什么都不做（与常见编辑器一致）。</summary>
    public bool NavigateBack() => NavigateTo(_navigation.Back(EditorBox.CaretOffset));

    /// <summary>Alt+→：重放刚回退过的落点。</summary>
    public bool NavigateForward() => NavigateTo(_navigation.Forward(EditorBox.CaretOffset));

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

    /// <summary>选中并滚动到指定区间；选中态本身就是"你要找的就是这里"的提示。</summary>
    private void GoToSpan(SourceRange range)
    {
        // 跳转前先记下当前位置：Alt+← 要能回到"跳之前看的那段代码"。
        _navigation.Push(EditorBox.CaretOffset);
        var document = EditorBox.Document;
        var start = Math.Clamp(range.Start, 0, document.TextLength);
        var length = Math.Clamp(range.Length, 0, document.TextLength - start);

        // 旧的 Syntax 高亮是"上一个目标"，跳转后继续留着会让人以为是这次的结果。
        ClearSpanHighlight();

        EditorBox.Select(start, length);
        EditorBox.CaretOffset = start;
        if (document.LineCount > 0)
        {
            EditorBox.ScrollToLine(document.GetLineByOffset(start).LineNumber);
        }

        EditorBox.Focus();
    }

    /// <summary>
    /// 高亮源码区间并滚动到可见处（不移动插入符、不抢焦点，避免打断"在结果区浏览、在编辑器对照"的操作流）。
    /// </summary>
    public void HighlightSpan(int start, int length, bool scrollIntoView = true)
    {
        var document = EditorBox.Document;
        start = Math.Clamp(start, 0, document.TextLength);
        length = Math.Clamp(length, 0, document.TextLength - start);
        if (length <= 0)
        {
            ClearSpanHighlight();
            return;
        }

        _spanHighlight.Set(start, length);
        if (scrollIntoView)
        {
            EnsureVisible(start);
        }
    }

    public void ClearSpanHighlight() => _spanHighlight.Clear();

    /// <summary>当前是否有区间高亮（供自动化验收断言，不参与业务逻辑）。</summary>
    public bool HasSpanHighlight => _spanHighlight.IsActive;

    /// <summary>把参数提示的"当前实参"同步到编辑器里的底色高亮。</summary>
    /// <remarks>
    /// 插入符停在实参里不动时也要能看见"它属于哪一个参数"——浮层说"这里是第 2 位"，
    /// 代码里却没有对应标记时，用户得自己数字符找位置。空区间（刚敲完逗号）不画：
    /// 那时圈出任何范围都是错的。
    /// </remarks>
    private void SyncParameterHighlight() => HighlightParameterArgument(_parameterHint.ActiveArgument);

    /// <summary>高亮"当前正在填的实参"；空区间等同清除。自动化验收与离屏渲染也走这里。</summary>
    public void HighlightParameterArgument(SourceRange range)
    {
        if (range.IsEmpty)
        {
            _parameterHighlight.Clear();
            return;
        }

        _parameterHighlight.Set(range.Start, range.Length);
    }

    /// <summary>当前是否有实参区间高亮（供自动化验收断言，不参与业务逻辑）。</summary>
    public bool HasParameterHighlight => _parameterHighlight.IsActive;

    // ---- 可跳转提示（Ctrl + 悬停） ----

    /// <summary>当前是否有"可跳转"下划线（供自动化验收断言，不参与业务逻辑）。</summary>
    public bool HasNavigationAffordance => _navigationLink.IsActive;

    /// <summary>
    /// 更新"按住 Ctrl 悬停在可跳转片段上"的提示：指针变手型 + 下划线 + 极淡底色。
    /// </summary>
    /// <remarks>
    /// 【为什么需要这个提示】<c>Ctrl+点击</c> 是本项目"看定义"的主手势（与 dnSpy / VS 一致），
    /// 但它是**隐形的**：光看代码没有任何线索告诉你"这里按下去会跳"。dnSpy 用固定蓝色超链接解决，
    /// 代价是整屏代码都被染成链接色；这里改成"按住 Ctrl 才亮"，平时保持代码原貌。
    /// <para>
    /// 【为什么不问语义服务"这里有没有定义"】每次鼠标移动都建一次语义模型是不可能的（每秒几十次）。
    /// 这里只做启发式：标识符 → 给提示。真的按下去时如果没定义，什么也不会发生——
    /// 这比"提示了能点、结果点不动"的差别小得多，因为后者也需要用户先按一次才知道。
    /// </para>
    /// </remarks>
    private void UpdateNavigationAffordance(Point point)
    {
        if (SemanticService is null || Keyboard.Modifiers != ModifierKeys.Control)
        {
            ClearNavigationAffordance();
            return;
        }

        var position = EditorBox.GetPositionFromPoint(point);
        if (position is null)
        {
            ClearNavigationAffordance();
            return;
        }

        var offset = EditorBox.Document.GetOffset(position.Value.Location);

        // 注释与字符串里的字不是"能跳过去的东西"，给下划线等于骗人。
        if (_contextIndex.IsInCommentOrString(offset))
        {
            ClearNavigationAffordance();
            return;
        }

        // 按行取文本：WordSpan 只在同一行内找词，没必要为每次鼠标移动复制整篇文本。
        var line = EditorBox.Document.GetLineByOffset(offset);
        var span = WordSpan.At(EditorBox.Document.GetText(line.Offset, line.Length), offset - line.Offset);
        ShowNavigationAffordance(span.IsEmpty ? span : new SourceRange(span.Start + line.Offset, span.Length));
    }

    /// <summary>给指定区间加"可跳转"提示；空区间等同清除。</summary>
    /// <remarks>公开是为了离屏渲染与自动化验收：鼠标路径也走这里，两者看到的一定是同一版。</remarks>
    public void ShowNavigationAffordance(SourceRange span)
    {
        if (span.IsEmpty)
        {
            ClearNavigationAffordance();
            return;
        }

        _navigationLink.Set(span.Start, span.Length);
        EditorBox.TextArea.Cursor = Cursors.Hand;
    }

    public void ClearNavigationAffordance()
    {
        _navigationLink.Clear();
        EditorBox.TextArea.Cursor = Cursors.IBeam;
    }

    /// <summary>Ctrl 按下/松开不产生 <c>MouseMove</c>，但提示要立刻出现/消失：用最后已知的鼠标位置重算一次。</summary>
    private void RefreshNavigationAffordance()
    {
        if (!_hoverKnown)
        {
            return;
        }

        UpdateNavigationAffordance(_hoverPoint);
    }

    /// <summary>区间起点不在视口内才滚动，否则每次选中都跳一下会把眼睛晃花。</summary>
    private void EnsureVisible(int offset)
    {
        var document = EditorBox.Document;
        if (document.LineCount == 0)
        {
            return;
        }

        var line = document.GetLineByOffset(Math.Clamp(offset, 0, document.TextLength));
        var textView = EditorBox.TextArea.TextView;
        var lineNumber = line.LineNumber;

        if (textView.VisualLinesValid)
        {
            var visible = textView.VisualLines.Any(
                visualLine => visualLine.FirstDocumentLine.LineNumber <= lineNumber &&
                              lineNumber <= visualLine.LastDocumentLine.LineNumber);
            if (visible)
            {
                return;
            }
        }

        EditorBox.ScrollToLine(lineNumber);
        var current = EditorBox.VerticalOffset;
        EditorBox.ScrollToVerticalOffset(Math.Max(0, current - (EditorBox.ViewportHeight / 3)));
    }

}
