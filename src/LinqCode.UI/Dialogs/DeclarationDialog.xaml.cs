using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Editor;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// "转到定义"在**没有源码**时的展示窗口：把符号写成一份只读的 C# 声明骨架，并允许逐层点进去。
/// </summary>
/// <remarks>
/// 【为什么是独立窗口而不是新页签】查询结果区（Grid / SQL / IL / Syntax）表达的是"这段查询产生了什么"，
/// 声明视图表达的是"某个外部类型长什么样"，两者生命周期也不同——查询一跑，结果全换，但声明窗口还在。
/// 混进结果页签会让"当前查询的输出"这个概念失焦。
/// <para>
/// 【为什么用编辑器控件】声明骨架是多行代码，需要行号、着色、整块复制。
/// 只读 <see cref="System.Windows.Controls.TextBox"/> 三样都做不到，而 AvalonEdit 已经在项目里了。
/// </para>
/// <para>
/// 【为什么成员行要能点】骨架是一份"目录"：看 <c>System.String</c> 时列着 200 个成员，
/// 而"这一条重载收什么参数、有没有文档"必须再往下看一层。dnSpy 里同样的动作是点超链接跳进成员页。
/// 这里不新开窗口，而是把当前视图**推进栈**再重画——用户的心理模型是"在同一条路径上深入"，
/// 而不是"打开了一堆窗口"。返回（按钮或 Alt+←）退回上一屏。
/// </para>
/// <para>
/// 【导航为什么用回调而不是直接拿语义服务】UI 层不引用 Roslyn，声明视图的"下一次查询"由调用方注入：
/// 窗口只知道"有个键，给我下一条结果"。这也让窗口可以在没有服务时（例如自动化截图）只做展示。
/// </para>
/// <para>
/// 主题在打开时注入一次即可：窗口是模态的，活不过一次主题切换；
/// 即使用户开着它去改设置，<see cref="ThemeManager.ThemeChanged"/> 也会补一次重绘。
/// </para>
/// </remarks>
public partial class DeclarationDialog : Window
{
    private readonly IHighlightingDefinition _highlighting;
    private readonly Func<string, CancellationToken, Task<DefinitionResult>>? _describe;
    private readonly LinkSpanColorizer _link;

    /// <summary>导航栈：只存"来过的视图"，不存键——回到上一屏要的就是那一屏本身。</summary>
    private readonly List<DefinitionResult> _history = new();

    private DefinitionResult _current = DefinitionResult.None;
    private string _summary = string.Empty;

    /// <summary>当前悬停锚点的标识（行首偏移 + 键）：用来跳过"同一行内的重复移动"。</summary>
    private string? _hoverTag;

    private CancellationTokenSource? _navigateCts;
    private bool _navigating;

    /// <param name="result">第一屏内容（<see cref="DefinitionKind.Metadata"/> 才有可点的成员行）。</param>
    /// <param name="describe">
    /// 取"下一屏"的回调：入参是 <see cref="DeclarationAnchor.Key"/>，返回新视图。
    /// 为 null 时窗口退化成只读文本（仍会显示悬停提示，但点了没反应）。
    /// </param>
    public DeclarationDialog(
        DefinitionResult result,
        Func<string, CancellationToken, Task<DefinitionResult>>? describe = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        InitializeComponent();

        _describe = describe;
        _highlighting = SyntaxHighlightingTheme.Create();
        Viewer.SyntaxHighlighting = _highlighting;

        // 悬停提示：与编辑器里 Ctrl+悬停共用同一套视觉（下划线 + 淡底），
        // 用户在两个地方看到的是"同一种可点击"，不必分别学。
        _link = new LinkSpanColorizer(Viewer.TextArea.TextView);

        Viewer.MouseMove += OnViewerMouseMove;
        Viewer.MouseLeave += OnViewerMouseLeave;
        Viewer.PreviewMouseLeftButtonUp += OnViewerMouseUp;

        Render(result);
        SyntaxHighlightingTheme.Apply(_highlighting, this);

        // 着色在构造期注入后要重建文字行才会生效（与编辑器里同一套机制）。
        Loaded += (_, _) => Viewer.TextArea.TextView.Redraw();
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    /// <summary>当前显示的声明（导航会换掉它；离屏渲染与自动化验收据此断言）。</summary>
    public DefinitionResult Current => _current;

    /// <summary>导航栈深度：0 表示还在最初那一屏。</summary>
    public int NavigationDepth => _history.Count;

    /// <summary>是否有可点的成员行（没有服务时为 false——灯亮着却点不动最气人）。</summary>
    public bool CanNavigate => _describe is not null && _current.HasAnchors;

    /// <summary>
    /// 进入某个锚点的悬停态：加下划线、指针变手型、标题区显示提示。
    /// </summary>
    /// <remarks>鼠标路径与离屏渲染走同一个入口，否则截图里看到的不是用户看到的那一版。</remarks>
    public void HoverAnchor(DeclarationAnchor anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        SetHover(anchor);
    }

    protected override void OnClosed(EventArgs e)
    {
        _navigateCts?.Cancel();
        _navigateCts?.Dispose();
        _navigateCts = null;
        ThemeManager.ThemeChanged -= OnThemeChanged;
        base.OnClosed(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        SyntaxHighlightingTheme.Apply(_highlighting, this);
        Viewer.TextArea.TextView.Redraw();
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Viewer.Text);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // 剪贴板被别的进程占着时会抛 COMException，弹窗报错比"什么也没发生"更烦。
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => GoBack();

    /// <summary><c>Alt+←</c> 返回上一屏：与浏览器/IDE 的"后退"同一个手势。</summary>
    /// <remarks>
    /// 只认 Alt 组合：单独的方向键在只读编辑器里是移动插入符，抢过来会让"翻着看"变成"退出去"。
    /// </remarks>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt && _history.Count > 0)
        {
            e.Handled = true;
            GoBack();
        }
    }

    // ---- 导航 ----

    private void GoBack()
    {
        if (_history.Count == 0)
        {
            return;
        }

        var previous = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        Render(previous);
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

    private async Task NavigateAsync(DeclarationAnchor anchor)
    {
        if (_describe is null || _navigating)
        {
            return;
        }

        _navigating = true;
        var previousCursor = Cursor;
        Cursor = Cursors.Wait;
        try
        {
            _navigateCts?.Cancel();
            _navigateCts?.Dispose();
            var cts = new CancellationTokenSource();
            _navigateCts = cts;

            var next = await _describe(anchor.Key, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (next.IsEmpty)
            {
                // 解析不到就留在原地，但要说一句话：静默无反应会让人以为窗口卡了。
                MetaText.Text = LocalizationHub.Current?.Format(
                    "Declaration.Meta.Unresolved",
                    DescribeMeta(_current),
                    anchor.Title)
                    ?? $"{DescribeMeta(_current)}  ·  Could not resolve {anchor.Title}";
                return;
            }

            _history.Add(_current);
            Render(next);
        }
        catch (OperationCanceledException)
        {
            // 连点两次时前一次作废，什么都不用做。
        }
        catch (Exception)
        {
            MetaText.Text = LocalizationHub.Current?.Format(
                "Declaration.Meta.ResolveFailed",
                DescribeMeta(_current),
                anchor.Title)
                ?? $"{DescribeMeta(_current)}  ·  Failed to resolve {anchor.Title}";
        }
        finally
        {
            Cursor = previousCursor;
            _navigating = false;
        }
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

    // ---- 渲染 ----

    /// <summary>
    /// 把一份 <see cref="DefinitionResult"/> 画到窗口上（首屏与每次导航都走这里）。
    /// </summary>
    /// <remarks>
    /// 高度每次按新内容重估：成员视图常常只有一行，若沿用上一屏的 760 高，
    /// 用户看到的是"点了一下，内容没了"，其实内容就在顶上那一行。
    /// </remarks>
    private void Render(DefinitionResult result)
    {
        _current = result;
        Title = result.Title;
        TitleText.Text = result.Title;
        MetaText.Text = DescribeMeta(result);
        Height = EstimateHeight(result);

        _summary = result.Documentation ?? string.Empty;
        SummaryText.Text = _summary;
        SummaryText.Visibility = _summary.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // 换内容后旧的悬停态必须清掉：锚点偏移是按上一份文本算的，留着会画到别的行上。
        _hoverTag = null;
        _link.Clear();
        Viewer.TextArea.Cursor = Cursors.IBeam;
        HoverText.Text = string.Empty;
        HoverText.Visibility = Visibility.Collapsed;

        Viewer.Text = result.Declaration;
        Viewer.ScrollToHome();
        BackButton.IsEnabled = _history.Count > 0;
    }

    /// <summary>按行数估算初始高度：约 18 px/行 + 头部与按钮区，夹在 [260, 760] 之间。</summary>
    /// <remarks>
    /// 用估算而不是 <c>SizeToContent</c>：那个属性只对"窗口刚开始显示"生效，
    /// 而 AvalonEdit 的行高要等布局完成才知道，配合起来会出现窗口先小后跳的闪烁。
    /// </remarks>
    private static double EstimateHeight(DefinitionResult result)
    {
        var lines = 1;
        foreach (var character in result.Declaration)
        {
            if (character == '\n')
            {
                lines++;
            }
        }

        return Math.Clamp((lines * 18) + 150, 260, 760);
    }

    /// <summary>副标题：来源（程序集或"当前查询"）+ 可点提示 + 截断提示。</summary>
    private static string DescribeMeta(DefinitionResult result)
    {
        var loc = LocalizationHub.Current;
        var parts = new List<string>(4);
        if (result.Kind == DefinitionKind.Metadata)
        {
            parts.Add(string.IsNullOrEmpty(result.AssemblyName)
                ? loc?["Declaration.Meta.AssemblyUnknown"] ?? "From a referenced assembly"
                : loc?.Format("Declaration.Meta.Assembly", result.AssemblyName)
                    ?? $"From assembly {result.AssemblyName}");
            parts.Add(loc?["Declaration.Meta.DeclarationsOnly"] ?? "Declarations only, no implementation");
        }
        else
        {
            parts.Add(loc?["Declaration.Meta.CurrentQuery"] ?? "Current query");
        }

        if (result.HasAnchors)
        {
            parts.Add(loc?["Declaration.Meta.MembersClickable"] ?? "Members are clickable");
        }

        if (result.IsTrimmed)
        {
            parts.Add(loc?["Declaration.Meta.Trimmed"] ?? "Too many members; some omitted");
        }

        return string.Join("  ·  ", parts);
    }
}
