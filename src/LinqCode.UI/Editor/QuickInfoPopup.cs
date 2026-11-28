using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Editor;

/// <summary>
/// 悬停快速信息浮层：像 VS / dnSpy 那样，在符号下方给出"分类 + 签名 + 文档摘要 + 来源"。
/// </summary>
/// <remarks>
/// 【为什么不直接用 <see cref="ToolTip"/>】系统 ToolTip 只有一行等宽文字，既不能给签名上色，
/// 也不能把摘要与来源分层；而读悬停的人要的正是"这行是签名、下面这段是解释"。
/// dnSpy 的悬停之所以一眼能读，是因为它把三块信息排版分开了，这里照同一套层次做：
/// 首行签名（等宽 + 符号名着色）、摘要（正文字体、自动换行、限宽）、页脚来源（弱化小字）。
/// <para>
/// 【为什么用 <see cref="Popup"/> 而不是 ToolTip】与参数提示浮层保持一致：都不抢焦点、不进入
/// 焦点遍历，鼠标移开就收，不会出现"点一下代码反而把浮层钉住"的情况。
/// </para>
/// <para>
/// 主题色一律在显示时解析（<see cref="CompletionVisuals.Resolve"/>），因为浮层是独立窗口，
/// 在构造期缓存画刷会在切换深浅色后留下旧颜色。
/// </para>
/// </remarks>
internal sealed class QuickInfoPopup
{
    private const double MaxContentWidth = 560;

    private Popup? _popup;
    private QuickInfoResult? _current;

    public bool IsOpen => _popup is { IsOpen: true };

    /// <summary>当前显示的符号范围（用户文档坐标）。</summary>
    public QuickInfoResult? Current => _current;

    /// <summary>指针落点是否仍在当前浮层所描述的符号内——用来避免"同一 token 内微动就重建"的闪烁。</summary>
    public bool Covers(int offset) =>
        _current is { } info && offset >= info.Start && offset < info.Start + Math.Max(1, info.Length);

    public void Show(UIElement target, Point point, QuickInfoResult info)
    {
        _popup ??= new Popup
        {
            PlacementTarget = target,
            Placement = PlacementMode.Relative,
            AllowsTransparency = true,
            StaysOpen = true,
        };

        _current = info;
        _popup.Child = BuildContent(info);
        _popup.HorizontalOffset = Math.Max(0, point.X + 14);
        _popup.VerticalOffset = Math.Max(0, point.Y + 20);
        _popup.IsOpen = true;
    }

    public void Hide()
    {
        if (_popup is { IsOpen: true })
        {
            _popup.IsOpen = false;
        }

        _current = null;
    }

    public void Shutdown()
    {
        Hide();
        _popup = null;
    }

    /// <summary>
    /// 构造浮层内容（不含 Popup 与定位）。
    /// </summary>
    /// <remarks>
    /// 画刷解析做成参数而不是内部直接查资源，是为了让离屏渲染验收能在没有 <see cref="Application"/>
    /// 的环境里指定一套主题资源字典——测试进程里创建 Application 会把 <c>Application.Current</c>
    /// 钉在那个线程上，其它依赖它的视图模型会跟着串线。
    /// </remarks>
    internal static FrameworkElement BuildContentForTest(QuickInfoResult info, Func<string, Brush> resolve) =>
        BuildContent(info, resolve);

    private static FrameworkElement BuildContent(QuickInfoResult info) =>
        BuildContent(info, Themed);

    /// <summary>生产环境的画刷来源：当前主题资源；缺项时给一个能读的兜底色。</summary>
    private static Brush Themed(string key) => key switch
    {
        "CompletionPopupBackgroundBrush" => CompletionVisuals.Resolve(key, Brushes.White),
        _ => CompletionVisuals.Resolve(key),
    };

    private static FrameworkElement BuildContent(QuickInfoResult info, Func<string, Brush> resolve)
    {
        var foreground = resolve("ForegroundBrush");
        var muted = resolve("MutedForegroundBrush");
        var border = resolve("CompletionPopupBorderBrush");
        var background = resolve("CompletionPopupBackgroundBrush");

        var stack = new StackPanel { Orientation = Orientation.Vertical, MaxWidth = MaxContentWidth };

        stack.Children.Add(BuildHeader(info, foreground, resolve(CompletionVisuals.GlyphBrushKeyFor(info.Kind ?? string.Empty, info.Kind ?? string.Empty))));
        if (!string.IsNullOrWhiteSpace(info.Container))
        {
            stack.Children.Add(new TextBlock
            {
                Text = info.Container,
                Margin = new Thickness(22, 1, 0, 0),
                FontSize = 11,
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        if (!string.IsNullOrWhiteSpace(info.Documentation))
        {
            stack.Children.Add(new Border
            {
                BorderBrush = border,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Margin = new Thickness(0, 6, 0, 0),
                Padding = new Thickness(0, 5, 0, 0),
                Child = new TextBlock
                {
                    Text = info.Documentation,
                    FontSize = 12,
                    LineHeight = 18,
                    Foreground = foreground,
                    TextWrapping = TextWrapping.Wrap,
                },
            });
        }

        var footer = BuildFooter(info, muted);
        if (footer is not null)
        {
            stack.Children.Add(footer);
        }

        return new Border
        {
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(10, 6, 10, 7),
            Child = stack,
            // 浮层不接收焦点：悬停是"看"，点击该继续落到代码上。
            Focusable = false,
        };
    }

    /// <summary>首行：分类色块 + 等宽签名（符号名单独着色，扫一眼就能定位"说的是哪个名字"）。</summary>
    private static FrameworkElement BuildHeader(QuickInfoResult info, Brush foreground, Brush accent)
    {
        var kind = info.Kind ?? string.Empty;
        var glyph = CompletionVisuals.GlyphFor(kind);

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Border
        {
            Background = accent,
            CornerRadius = new CornerRadius(2),
            Width = 16,
            Height = 16,
            Margin = new Thickness(0, 1, 6, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = glyph,
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Consolas, Cascadia Mono"),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });

        var signature = new TextBlock
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12.5,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };

        AppendSignature(signature, info, accent, foreground);
        panel.Children.Add(signature);
        return panel;
    }

    /// <summary>
    /// 把签名拆成"前缀 + 符号名 + 后缀"三段，只给符号名上色。
    /// </summary>
    /// <remarks>
    /// 不做语法着色（把每个类型/关键字分别染色）：这里没有词法分析器，靠猜只会染错；
    /// 而悬停要回答的核心问题是"这个名字是什么"，只染名字既准确又够用。
    /// </remarks>
    private static void AppendSignature(TextBlock target, QuickInfoResult info, Brush accent, Brush foreground)
    {
        var text = info.Text;
        var simpleName = SimpleName(info.QualifiedName);
        var index = simpleName is null ? -1 : IndexOfIdentifier(text, simpleName);
        if (simpleName is null || index < 0)
        {
            target.Inlines.Add(new Run(text) { Foreground = foreground });
            return;
        }

        if (index > 0)
        {
            target.Inlines.Add(new Run(text[..index]) { Foreground = foreground });
        }

        target.Inlines.Add(new Run(simpleName)
        {
            Foreground = accent,
            FontWeight = FontWeights.SemiBold,
        });
        target.Inlines.Add(new Run(text[(index + simpleName.Length)..]) { Foreground = foreground });
    }

    /// <summary>完整名的最后一段（<c>System.Collections.Generic.List&lt;int&gt;</c> → <c>List&lt;int&gt;</c>）。</summary>
    private static string? SimpleName(string? qualifiedName)
    {
        if (string.IsNullOrWhiteSpace(qualifiedName))
        {
            return null;
        }

        var lastDot = qualifiedName.LastIndexOf('.');
        return lastDot < 0 ? qualifiedName : qualifiedName[(lastDot + 1)..];
    }

    /// <summary>在签名里找这个标识符（要求它前面不是标识符字符，避免命中 <c>ConsoleApplication</c>）。</summary>
    private static int IndexOfIdentifier(string text, string identifier)
    {
        var start = 0;
        while (start <= text.Length - identifier.Length)
        {
            var index = text.IndexOf(identifier, start, StringComparison.Ordinal);
            if (index < 0)
            {
                return -1;
            }

            var beforeOk = index == 0 || !IsIdentifierChar(text[index - 1]);
            var after = index + identifier.Length;
            var afterOk = after >= text.Length || !IsIdentifierChar(text[after]);
            if (beforeOk && afterOk)
            {
                return index;
            }

            start = index + 1;
        }

        return -1;
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_';

    /// <summary>页脚：程序集来源 + 可用手势提示；两样都没有时不画。</summary>
    private static FrameworkElement? BuildFooter(QuickInfoResult info, Brush muted)
    {
        var parts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(info.AssemblyName))
        {
            parts.Add(LocalizationHub.Current?.Format("QuickInfo.Assembly", info.AssemblyName)
                ?? $"Assembly {info.AssemblyName}");
        }

        if (parts.Count == 0)
        {
            return null;
        }

        // 手势提示只在真的能用时提：悬停得到结果就说明有语义服务，Ctrl+单击 必然可用。
        parts.Add(LocalizationHub.Current?["QuickInfo.GoToDefinition"] ?? "Ctrl+Click Go to Definition");

        return new TextBlock
        {
            Text = string.Join("　·　", parts),
            Margin = new Thickness(0, 5, 0, 0),
            FontSize = 10,
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap,
        };
    }
}
