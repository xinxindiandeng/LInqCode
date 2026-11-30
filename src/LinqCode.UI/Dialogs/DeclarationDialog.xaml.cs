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
