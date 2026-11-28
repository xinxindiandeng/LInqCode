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
internal sealed class ParameterHintController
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

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    private UIElement Build(SignatureHelp help, int activeIndex)
    {
        var foreground = CompletionVisuals.Resolve("ForegroundBrush", Brushes.Black);
        var muted = CompletionVisuals.Resolve("MutedForegroundBrush", Brushes.Gray);
        var accent = CompletionVisuals.Resolve("ParameterHintActiveBrush", Brushes.DodgerBlue);

        var stack = new StackPanel { Orientation = Orientation.Vertical };
        for (var index = 0; index < help.Signatures.Count; index++)
        {
            var hint = help.Signatures[index];
            var primary = index == activeIndex;
            var row = BuildSignature(hint, primary, foreground, muted, accent);
            if (index > 0)
            {
                // 多条重载挤在一起时很难分行读，给每条留一点行距。
                row.Margin = new Thickness(0, 2, 0, 0);
            }

            stack.Children.Add(row);

            // 只有主签名值得占第二行：其余是"还有别的重载"的旁证，附上说明反而更乱。
            if (primary && ActiveDocumentation(hint) is { } text)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = text,
                    Margin = new Thickness(0, 2, 0, 0),
                    Foreground = muted,
                    FontFamily = _editor.FontFamily,
                    FontSize = Math.Max(9, _editor.FontSize - 1.5),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 520,
                });
            }
        }

        if (help.Signatures.Count > 1)
        {
            stack.Children.Add(new TextBlock
            {
                // 不写"共 6 个"这种静态文案：计数本身就是"还有几条没看"的进度提示。
                Text = LocalizationHub.Current?.Format(
                    "ParameterHint.OverloadSwitch",
                    activeIndex + 1,
                    help.Signatures.Count)
                    ?? $"↑↓ Switch overload  {activeIndex + 1} / {help.Signatures.Count}",
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = muted,
                FontFamily = _editor.FontFamily,
                FontSize = Math.Max(9, _editor.FontSize - 2),
            });
        }

        return new Border
        {
            Background = CompletionVisuals.Resolve("ParameterHintBackgroundBrush", Brushes.White),
            BorderBrush = CompletionVisuals.Resolve("ParameterHintBorderBrush", Brushes.Gray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(9, 5, 9, 6),
            Child = stack,
            // 浮层本身不接收焦点：点一下就去干活，不该把插入符从代码里带走。
            Focusable = false,
        };
    }

    private FrameworkElement BuildSignature(
        SignatureHint hint,
        bool primary,
        Brush foreground,
        Brush muted,
        Brush accent)
    {
        var text = primary ? foreground : muted;
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };

        // 签名形如 "Foo(int a, string b)"，参数要拆成独立元素才能单独高亮，所以只取到左括号为止。
        var open = hint.Signature.IndexOf('(');
        panel.Children.Add(Chunk(open >= 0 ? hint.Signature[..(open + 1)] : hint.Signature, text));

        for (var index = 0; index < hint.Parameters.Count; index++)
        {
            if (index > 0)
            {
                panel.Children.Add(Chunk(", ", muted));
            }

            panel.Children.Add(ParameterBlock(
                hint.Parameters[index],
                primary && index == hint.ActiveParameter,
                text,
                accent));
        }

        panel.Children.Add(Chunk(")", text));
        return panel;
    }

    private TextBlock Chunk(string content, Brush foreground) => new()
    {
        Text = content,
        Foreground = foreground,
        FontFamily = _editor.FontFamily,
        FontSize = _editor.FontSize,
    };

    /// <summary>当前形参：整段（含类型）换成主色 + 半粗 + 淡底色，扫一眼就能定位"轮到这一位"。</summary>
    private UIElement ParameterBlock(ParameterHint parameter, bool active, Brush foreground, Brush accent)
    {
        var block = Chunk(parameter.Label, active ? accent : foreground);
        if (!active)
        {
            return block;
        }

        block.FontWeight = FontWeights.SemiBold;
        var tint = accent is SolidColorBrush solid ? solid.Color : Colors.DodgerBlue;
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x28, tint.R, tint.G, tint.B)),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(2, 0, 2, 0),
            Child = block,
        };
    }

    /// <summary>当前形参的说明文字；没有文档时返回 null（不留空行——类型和名字在上面的签名里已经高亮过了）。</summary>
    private static string? ActiveDocumentation(SignatureHint hint)
    {
        if (hint.ActiveParameter < 0 || hint.ActiveParameter >= hint.Parameters.Count)
        {
            return null;
        }

        var parameter = hint.Parameters[hint.ActiveParameter];
        return string.IsNullOrWhiteSpace(parameter.Documentation) ? null : parameter.Documentation;
    }
}
