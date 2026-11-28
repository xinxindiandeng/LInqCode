using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Editor;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Layout;
using LinqCode.Core.Text;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

/// <summary>
/// 一个文档的编辑器面板：文本同步、C# 着色、主题切换、光标行列回填。
/// </summary>
/// <remarks>
/// 为什么这块逻辑留在 code-behind 而不是视图模型：
/// <list type="bullet">
/// <item><c>TextEditor.Text</c> 不是样式属性也不是可绑定属性，XAML 里绑不上；</item>
/// <item>着色要改控件内部的行渲染器，属于纯视图操作；</item>
/// <item>数据层（<see cref="ArcDocument"/>）据此保持零界面依赖，两个前端才能共用。</item>
/// </list>
/// </remarks>
public partial class DocumentPane : UserControl
{
    /// <summary>防回环：编辑器的 TextChanged 与文档的 Code 变更互相触发。</summary>
    private bool _syncingText;

    private ArcDocument? _document;
    private ArcShellSettings? _settings;
    private readonly BreakpointMargin _breakpointMargin = new();
    private readonly BookmarkMargin _bookmarkMargin = new();

    /// <summary>单个文档的书签集合；只存行号，见 <see cref="Bookmarks"/> 的备注。</summary>
    private readonly Bookmarks _bookmarks = new();

    /// <summary>多光标状态；AvaloniaEdit 只有单光标，附加区间另外画一层。</summary>
    private readonly MultiSelection _multi = new();

    /// <summary>当前展示的 AI 补全建议；Tab 接受、Esc/编辑/移动光标时清空。</summary>
    private string? _pendingAiCompletion;
    private CancellationTokenSource? _aiCompletionCts;
    private bool _applyingMulti;
    private SearchMatchRenderer? _multiRenderer;
    private ExecutionLineRenderer? _executionRenderer;
    private SearchMatchRenderer? _searchRenderer;

    /// <summary>缩进参考线：开关与宽度都来自壳层设置。</summary>
    private IndentGuideRenderer? _indentGuideRenderer;
    private SemanticEditor? _semantics;

    /// <summary>花括号折叠：扫描放在计时器里做，避免每次按键都全量扫一遍。</summary>
    private readonly BraceFoldingStrategy _foldingStrategy = new();
    private FoldingManager? _foldingManager;
    private DispatcherTimer? _foldingTimer;

    /// <summary>命中数上万时只画前若干处，否则滚动时每帧都要为上千个矩形建几何。</summary>
    private const int MaxHighlightedMatches = 1000;

    private IReadOnlyList<TextMatch> _matches = [];
    private TextMatch? _currentMatch;

    /// <summary>Alt+←/→ 的位置历史：转到行、转到定义都记一笔。</summary>
    private readonly NavigationHistory _navigation = new();

    /// <summary>隐藏结果面板前的行高：再次显示时回到用户拖出来的高度，而不是写死的 320。</summary>
    private GridLength _resultsHeight = new(320);

    // RootGrid 的行索引（见 DocumentPane.axaml）：0 工具栏 / 1 查找条 / 2 编辑器(*) /
    // 3 分隔条 / 4 结果区 / 5 状态栏。之前按「没有查找条」的五行走写死下标，
    // 插一行后整块错位：编辑器行被写成 5px（视口 0 行、整块空白），结果区被写成 320。
    // 所以这里给出名字，新增行时只要同步改这三行。
    private const int ToolbarRow = 0;
    private const int FindRow = 1;
    private const int EditorRow = 2;
    private const int SplitterRow = 3;
    private const int ResultsRow = 4;
    private const int StatusRow = 5;

    /// <summary>编辑器总行数，转到行对话框用它校验输入。</summary>
    public int LineCount => EditorBox.Document.LineCount;

    /// <summary>当前光标行（1 基）：F9 切换断点、调试菜单都读它。</summary>
    public int CaretLine => EditorBox.TextArea.Caret.Line;

    /// <summary>当前选中文本（无选中为空串）：AI 菜单把它组进提示词。</summary>
    public string SelectedText => EditorBox.SelectedText;

    public DocumentPane()
    {
        InitializeComponent();
        ConfigureEditor();
        _semantics = new SemanticEditor(EditorBox);

        EditorBox.TextChanged += OnEditorTextChanged;
        EditorBox.TextArea.Caret.PositionChanged += OnCaretPositionChanged;

        // Avalonia 的 ToggleButton 没有 Checked/Unchecked 事件，只能订阅 IsCheckedChanged。
        MatchCaseToggle.IsCheckedChanged += OnFindOptionChanged;
        WholeWordToggle.IsCheckedChanged += OnFindOptionChanged;
        RegexToggle.IsCheckedChanged += OnFindOptionChanged;

        // 主题切换要在「变体已经生效」之后再取色：事件里直接读 ActualThemeVariant 拿到的是旧值。
        ActualThemeVariantChanged += (_, _) =>
            Dispatcher.UIThread.Post(ApplyHighlighting, DispatcherPriority.Background);

        ApplyHighlighting();
    }

}
