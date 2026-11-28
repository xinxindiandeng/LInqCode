using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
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
    private void OnEditorMouseMove(object sender, MouseEventArgs e)
    {
        _hoverPoint = e.GetPosition(EditorBox);
        _hoverKnown = true;

        // 按住 Ctrl 时只做"可跳转"提示：VS 在这个手势下也不弹快速信息，
        // 两只浮层叠在同一个 token 上只会互相遮挡，而用户此刻的意图明确是"找能点的地方"。
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            _hoverTimer.Stop();
            CloseQuickInfo();
            UpdateNavigationAffordance(_hoverPoint);
            return;
        }

        ClearNavigationAffordance();
        _hoverTimer.Stop();
        if (SemanticService is null)
        {
            CloseQuickInfo();
            return;
        }

        // 指针在同一个符号内部微动不该"收掉再重建"：那会让浮层每 550 ms 闪一次。
        if (_quickInfo.IsOpen && _quickInfo.Covers(OffsetAt(_hoverPoint)))
        {
            return;
        }

        CloseQuickInfo();
        _hoverTimer.Start();
    }

    /// <summary>屏幕坐标 → 文档偏移；落在文本之外时返回 -1。</summary>
    private int OffsetAt(Point point)
    {
        var position = EditorBox.GetPositionFromPoint(point);
        return position is null ? -1 : EditorBox.Document.GetOffset(position.Value.Location);
    }

    private void OnEditorMouseLeave(object sender, MouseEventArgs e)
    {
        _hoverKnown = false;
        _hoverTimer.Stop();
        CloseQuickInfo();
        ClearNavigationAffordance();
    }

    private async void OnHoverTimerTick(object? sender, EventArgs e)
    {
        try
        {
            await ShowHoverInfoAsync();
        }
        catch (Exception ex)
        {
            // async void 事件处理器不能让异常冒到 Dispatcher。
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private async Task ShowHoverInfoAsync()
    {
        _hoverTimer.Stop();
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        var position = EditorBox.GetPositionFromPoint(_hoverPoint);
        if (position is null)
        {
            return;
        }

        var offset = EditorBox.Document.GetOffset(position.Value.Location);

        // 注释与字符串里的字没有符号可讲，去问语义服务只会得到一个不相干的答案。
        if (_contextIndex.IsInCommentOrString(offset))
        {
            CloseQuickInfo();
            return;
        }

        if (_quickInfo.IsOpen && _quickInfo.Covers(offset))
        {
            return;
        }

        QuickInfoResult? info;
        try
        {
            info = await service.GetQuickInfoAsync(Snapshot, offset, CancellationToken.None);
        }
        catch (Exception)
        {
            return;
        }

        if (info is null || EditorBox.IsMouseOver == false)
        {
            return;
        }

        // 取结果期间指针可能已经走开，或落到另一个符号上：过期结果不显示。
        if (OffsetAt(_hoverPoint) is var latest && latest >= 0 && !IsInside(info, latest))
        {
            return;
        }

        _quickInfo.Show(EditorBox, _hoverPoint, info);
    }

    private static bool IsInside(QuickInfoResult info, int offset) =>
        offset >= info.Start && offset < info.Start + Math.Max(1, info.Length);

    /// <summary>
    /// 用键盘看当前符号的快速信息（<c>Ctrl+I</c>）：悬停需要鼠标，键盘用户也得有同一条路。
    /// </summary>
    /// <remarks>
    /// 浮层贴在插入符所在符号的**行底部**，与鼠标悬停的位置感一致；不需要移动插入符，
    /// 因此不会打断"我正在这一行写代码"的状态。
    /// </remarks>
    public async Task ShowQuickInfoAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        var offset = EditorBox.CaretOffset;
        if (_contextIndex.IsInCommentOrString(offset))
        {
            return;
        }

        QuickInfoResult? info;
        try
        {
            info = await service.GetQuickInfoAsync(Snapshot, offset, CancellationToken.None);
        }
        catch (Exception)
        {
            return;
        }

        if (info is null)
        {
            return;
        }

        var document = EditorBox.Document;
        var start = Math.Clamp(info.Start, 0, Math.Max(0, document.TextLength - 1));
        var line = document.GetLineByOffset(start);
        var view = EditorBox.TextArea.TextView;
        var visual = view.GetVisualPosition(
            new TextViewPosition(line.LineNumber, (start - line.Offset) + 1),
            VisualYPosition.LineBottom);

        if (double.IsNaN(visual.X) || double.IsNaN(visual.Y) || double.IsInfinity(visual.X) || double.IsInfinity(visual.Y))
        {
            return;
        }

        // GetVisualPosition 给的是 TextView 坐标，浮层锚在 UserControl 上，先换算过去。
        var point = view.TranslatePoint(visual, EditorBox);
        _quickInfo.Show(EditorBox, point, info);
    }

    private void CloseQuickInfo() => _quickInfo.Hide();

}
