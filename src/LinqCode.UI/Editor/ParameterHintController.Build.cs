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
    // 构建内容：签名卡片、单个签名的高亮片段、参数块、当前参数的文档。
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
