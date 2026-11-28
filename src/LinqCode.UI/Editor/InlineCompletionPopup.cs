using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Editor;

/// <summary>
/// 内联补全的“幽灵文本”浮层：在插入符处叠一段灰色建议，Tab 接受、Esc 丢弃。
/// </summary>
/// <remarks>
/// 【为什么是 <see cref="Popup"/> 而不是行内绘制】AvalonEdit 没有“行内幽灵文本”层，
/// 自己往 <c>TextView</c> 里插渲染层要接管命中测试、滚动与换行计算，代价远超一个补全预览。
/// 弹出层锚在编辑器左上，插在插入符的视觉坐标上，视觉上就是“接着光标的那段淡字”。
/// <para>
/// 不接收焦点、不参与命中测试：用户看的还是代码，点击/输入照常落到编辑器。
/// 主题色在显示时解析（浮层是独立窗口，构造期缓存会在切主题后留旧色）。
/// </para>
/// </remarks>
internal sealed class InlineCompletionPopup
{
    private Popup? _popup;

    public bool IsOpen => _popup is { IsOpen: true };

    /// <summary>在 <paramref name="point"/>（编辑器坐标）处显示补全预览。</summary>
    public void Show(
        UIElement target,
        Point point,
        string text,
        double fontSize,
        FontFamily fontFamily)
    {
        _popup ??= new Popup
        {
            PlacementTarget = target,
            Placement = PlacementMode.Relative,
            AllowsTransparency = true,
            StaysOpen = true,
            IsHitTestVisible = false,
        };

        _popup.Child = BuildContent(text, fontSize, fontFamily);
        _popup.HorizontalOffset = Math.Max(0, point.X);
        _popup.VerticalOffset = Math.Max(0, point.Y);
        _popup.IsOpen = true;
    }

    public void Hide()
    {
        if (_popup is { IsOpen: true })
        {
            _popup.IsOpen = false;
        }
    }

    private static FrameworkElement BuildContent(string text, double fontSize, FontFamily fontFamily)
    {
        var muted = CompletionVisuals.Resolve("MutedForegroundBrush");
        var background = CompletionVisuals.Resolve("CompletionPopupBackgroundBrush");

        var stack = new StackPanel { Orientation = Orientation.Vertical };
        stack.Children.Add(new TextBlock
        {
            Text = text,
            FontFamily = fontFamily,
            FontSize = fontSize,
            Foreground = muted,
            TextWrapping = TextWrapping.NoWrap,
        });
        stack.Children.Add(new TextBlock
        {
            Text = LocalizationHub.Current?["Ai.Completion.Hint"] ?? "Tab 接受 · Esc 取消",
            FontSize = 10,
            Margin = new Thickness(0, 1, 0, 0),
            Foreground = muted,
        });

        // 半透明底只覆盖建议本身，避免灰色文字直接压在代码上读不清。
        return new Border
        {
            Background = background,
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4, 2, 6, 2),
            Child = stack,
            Focusable = false,
        };
    }
}
