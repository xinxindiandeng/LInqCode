using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Editor;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class DeclarationDialog : Window
{
    // 悬停：锚点命中、高亮切换、鼠标进出。鼠标移动与 SetHover 是同一状态机的两半。
    /// <summary>
    /// 进入某个锚点的悬停态：加下划线、指针变手型、标题区显示提示。
    /// </summary>
    /// <remarks>鼠标路径与离屏渲染走同一个入口，否则截图里看到的不是用户看到的那一版。</remarks>
    public void HoverAnchor(DeclarationAnchor anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        SetHover(anchor);
    }

    /// <summary>
    /// 单击成员行 → 取下一屏。拖动不算：那是在选文字准备复制。
    /// </summary>
    /// <remarks>
    /// 【为什么在 MouseUp 而不是 MouseDown 判定】只读编辑器里"按下并拖动"是选区的常规操作。
    /// 若在按下时就跳走，用户想复制一行方法签名会变成"点进去、还得再退回来"。
    /// 松手时检查 <see cref="ICSharpCode.AvalonEdit.TextEditor.SelectionLength"/>：
    /// 单击会把选区收成空，拖动会留下非空选区——这个差别正好就是"点击"与"拖选"的分界。
    /// </remarks>
    private async void OnViewerMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_describe is null || e.ChangedButton != MouseButton.Left || Viewer.SelectionLength > 0)
        {
            return;
        }

        if (AnchorAtPoint(e.GetPosition(Viewer)) is not { } anchor)
        {
            return;
        }

        // 吃掉这次抬起，避免 AvalonEdit 顺手把插入符放到行尾（用户看到的是"光标乱跳"）。
        e.Handled = true;
        await NavigateAsync(anchor);
    }

    // ---- 悬停 ----

    private void OnViewerMouseMove(object sender, MouseEventArgs e)
    {
        if (!_current.HasAnchors)
        {
            return;
        }

        SetHover(AnchorAtPoint(e.GetPosition(Viewer)));
    }

    private void OnViewerMouseLeave(object sender, MouseEventArgs e) => SetHover(null);

    /// <summary>切换悬停目标；<paramref name="anchor"/> 为 null 表示"离开可点区域"。</summary>
    private void SetHover(DeclarationAnchor? anchor)
    {
        if (anchor is null)
        {
            if (_hoverTag is null)
            {
                return;
            }

            _hoverTag = null;
            _link.Clear();
            Viewer.TextArea.Cursor = Cursors.IBeam;
            HoverText.Text = string.Empty;
            HoverText.Visibility = Visibility.Collapsed;
            return;
        }

        var tag = $"{anchor.Start}:{anchor.Key}";
        if (string.Equals(tag, _hoverTag, StringComparison.Ordinal))
        {
            return;
        }

        _hoverTag = tag;
        _link.Set(anchor.Start, anchor.Length);
        Viewer.TextArea.Cursor = Cursors.Hand;
        HoverText.Text = _describe is null
            ? anchor.Hint
            : LocalizationHub.Current?.Format("Declaration.Hover.Click", anchor.Hint)
                ?? $"{anchor.Hint}  Click to view";
        HoverText.Visibility = Visibility.Visible;
    }

    /// <summary>把鼠标点换算成声明文本里的偏移，再问当前视图"这里是哪个可点片段"。</summary>
    private DeclarationAnchor? AnchorAtPoint(Point point)
    {
        if (!_current.HasAnchors)
        {
            return null;
        }

        var position = Viewer.GetPositionFromPoint(point);
        return position is null ? null : _current.AnchorAt(Viewer.Document.GetOffset(position.Value.Location));
    }
}
