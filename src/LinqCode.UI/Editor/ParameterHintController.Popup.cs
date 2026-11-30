using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Editor;

internal sealed partial class ParameterHintController
{
    // 弹窗生命周期：刷新取签名 → 显示 → 定位 → 切换重载签名 → 隐藏/关闭。_cts 每次刷新换新，取消后不复用。
    /// <summary>按当前插入符位置重取并显示；不在实参列表里就收起。</summary>
    public async Task RefreshAsync()
    {
        if (_editor.IsReadOnly || !_editor.TextArea.IsKeyboardFocusWithin)
        {
            Hide();
            return;
        }

        var caret = _editor.CaretOffset;

        _cts?.Cancel();
        _cts?.Dispose();
        var cts = new CancellationTokenSource();
        _cts = cts;

        SignatureHelp help;
        try
        {
            help = await _fetch(caret, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            // 语言服务出错不能影响输入，静默收起即可。
            return;
        }

        // 取结果期间用户可能又敲了字，那次输入会重新触发，本次结果作废。
        if (cts.IsCancellationRequested || caret != _editor.CaretOffset)
        {
            return;
        }

        if (help.IsEmpty)
        {
            Hide();
            return;
        }

        // 换过位置就回到"服务端判断的最匹配那条"：用户切换是针对某一次调用做的决定，
        // 挪到另一个调用上还沿用旧偏移会莫名其妙地选中第 4 条。
        _offset = 0;
        Show(help);
    }

    /// <summary>
    /// 用 <c>↑/↓</c> 切换候选签名；返回 false 表示"这次按键我不管"，交还给编辑器。
    /// </summary>
    /// <remarks>
    /// 只有一条重载时也返回 false——让 <c>↑/↓</c> 老老实实移动插入符，
    /// 否则用户会遇上"按上箭头不动"的怪现象，而他只是想把光标挪到上一行。
    /// </remarks>
    public bool TryMove(int delta)
    {
        if (delta == 0 || _help is not { } help || help.Signatures.Count <= 1)
        {
            return false;
        }

        _offset += delta;
        Show(help);
        return true;
    }

    public void Hide()
    {
        _cts?.Cancel();

        var wasOpen = _popup is { IsOpen: true };
        if (wasOpen)
        {
            _popup!.IsOpen = false;
        }

        var hadHelp = _help is not null;
        _help = null;
        _offset = 0;

        if (wasOpen || hadHelp)
        {
            _changed?.Invoke();
        }
    }

    public void Shutdown()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        Hide();
        _popup = null;
    }

    private void Show(SignatureHelp help)
    {
        _help = help;

        _popup ??= new Popup
        {
            PlacementTarget = _editor.TextArea.TextView,
            Placement = PlacementMode.Relative,
            AllowsTransparency = true,
            StaysOpen = true,
        };

        var active = help.IndexAtOffset(_offset);
        _popup.Child = Build(help, active);
        Reposition();
        _popup.IsOpen = true;

        // 换过 Child 之后 ActualWidth 才有值，再定位一次让内容不越界。
        Reposition();
        _changed?.Invoke();
    }

    private void Reposition()
    {
        if (_popup is null)
        {
            return;
        }

        var view = _editor.TextArea.TextView;
        var point = view.GetVisualPosition(
            new TextViewPosition(_editor.TextArea.Caret.Location),
            VisualYPosition.LineBottom);

        if (!IsFinite(point.X) || !IsFinite(point.Y))
        {
            // 行还没生成（刚折叠/刚滚动）时先不动，下一次刷新会修正。
            return;
        }

        _popup.HorizontalOffset = Math.Max(0, point.X);
        _popup.VerticalOffset = point.Y + 2;
    }
}
