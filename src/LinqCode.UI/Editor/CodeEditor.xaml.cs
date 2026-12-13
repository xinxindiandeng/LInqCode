using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Queries;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public readonly record struct CaretPosition(int Line, int Column);

public partial class CodeEditor : UserControl
{
    private readonly BreakpointMargin _breakpointMargin;
    private readonly BookmarkMargin _bookmarkMargin = new();

    /// <summary>单个文档的书签集合；只存行号，见 <see cref="LinqCode.Core.Text.Bookmarks"/> 的备注。</summary>
    private readonly Bookmarks _bookmarks = new();

    /// <summary>多光标状态；两个编辑器库都没有原生支持，输入与绘制都由本类接管。</summary>
    private readonly MultiSelection _multi = new();
    private bool _applyingMulti;
    private readonly BraceFoldingStrategy _foldingStrategy = new();
    private readonly DispatcherTimer _foldingTimer;
    private readonly DispatcherTimer _hoverTimer;
    private readonly TextMarkerService _markerService;
    private readonly IndentGuideRenderer _indentGuidesRenderer;
    private readonly SpanHighlightColorizer _spanHighlight;
    private readonly SpanHighlightColorizer _parameterHighlight;
    private readonly LinkSpanColorizer _navigationLink;
    private readonly CompletionController _completion;
    private readonly DispatcherTimer _completionTimer;
    private readonly ParameterHintController _parameterHint;
    private readonly DispatcherTimer _parameterTimer;
    private readonly IHighlightingDefinition _highlighting;
    private readonly QuickInfoPopup _quickInfo = new();
    private readonly InlineCompletionPopup _aiCompletionPopup = new();
    private readonly CodeContextIndex _contextIndex;

    /// <summary>当前停留的查找命中；查找条关闭或在别处失配时置空。</summary>
    private TextMatch? _currentMatch;

    /// <summary>Alt+←/→ 的位置历史：转到定义、转到行、查找跳转都记一笔。</summary>
    private readonly NavigationHistory _navigation = new();
    private FoldingManager? _foldingManager;
    private CancellationTokenSource? _diagnosticsCts;
    private CancellationTokenSource? _aiCompletionCts;

    /// <summary>当前展示的补全建议；Tab 接受时原样插入，Esc/编辑/移动光标时清空。</summary>
    private string? _pendingAiCompletion;
    private DocumentSnapshot? _snapshot;
    private Point _hoverPoint;
    private bool _hoverKnown;
    private bool _updating;
    private bool _suppressAutoCompletion;

    public CodeEditor()
    {
        InitializeComponent();
        EditorBox.Options.ConvertTabsToSpaces = true;
        EditorBox.Options.IndentationSize = 4;
        EditorBox.Options.EnableHyperlinks = false;
        EditorBox.Options.EnableEmailHyperlinks = false;

        // 自建着色定义：内置定义的颜色写死在 xshd 里，深色主题下关键字读不出来（见 SyntaxHighlightingTheme）。
        _highlighting = SyntaxHighlightingTheme.Create();
        EditorBox.SyntaxHighlighting = _highlighting;

        EditorBox.TextChanged += OnEditorTextChanged;
        EditorBox.TextArea.TextEntering += OnMultiTextEntering;
        EditorBox.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        EditorBox.Document.Changed += OnTextDocumentChanged;
        EditorBox.PreviewKeyDown += OnPreviewKeyDown;
        EditorBox.PreviewKeyUp += OnPreviewKeyUp;
        EditorBox.PreviewMouseLeftButtonDown += OnEditorPreviewMouseDown;
        EditorBox.PreviewMouseDown += OnEditorPreviewMouseDownSideButton;
        EditorBox.MouseMove += OnEditorMouseMove;
        EditorBox.MouseLeave += OnEditorMouseLeave;

        _contextIndex = new CodeContextIndex(EditorBox.Document);
        _markerService = new TextMarkerService(EditorBox);
        _indentGuidesRenderer = new IndentGuideRenderer(EditorBox);
        FindBar.QueryChanged += (_, _) => RefreshSearch(selectCurrent: false);
        FindBar.NextRequested += (_, _) => StepSearch(forward: true);
        FindBar.PreviousRequested += (_, _) => StepSearch(forward: false);
        FindBar.ReplaceRequested += (_, _) => ReplaceCurrentMatch();
        FindBar.ReplaceAllRequested += (_, _) => ReplaceAllMatches();
        FindBar.CloseRequested += (_, _) =>
        {
            CloseFind();
            EditorBox.Focus();
        };
        _spanHighlight = new SpanHighlightColorizer(EditorBox.TextArea.TextView);

        // 参数提示的实参高亮走第二个着色器：与 Syntax 选中高亮用途不同、颜色不同，可能同时出现。
        _parameterHighlight = new SpanHighlightColorizer(
            EditorBox.TextArea.TextView,
            "ParameterSpanHighlightBrush");

        // 第三个着色器：Ctrl 悬停时的"这一块能点"（下划线 + 淡底），与声明窗口共用同一套视觉。
        _navigationLink = new LinkSpanColorizer(EditorBox.TextArea.TextView);
        _breakpointMargin = new BreakpointMargin();
        _breakpointMargin.LineClicked += OnBreakpointLineClicked;
        EditorBox.TextArea.LeftMargins.Insert(0, _breakpointMargin);

        // 书签放在断点右边，两个边栏都能点，视觉上也不重叠。
        _bookmarkMargin.LineClicked += OnBookmarkLineClicked;
        EditorBox.TextArea.LeftMargins.Insert(1, _bookmarkMargin);

        _completion = new CompletionController(EditorBox, FetchCompletionsAsync);
        _completionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _completionTimer.Tick += OnCompletionTimerTick;

        _parameterHint = new ParameterHintController(EditorBox, FetchSignatureHelpAsync, SyncParameterHighlight);
        _parameterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _parameterTimer.Tick += OnParameterTimerTick;

        // 浮层相对 TextView 固定，滚动后位置就错了。滚动意味着用户在找别处的代码，直接收起。
        EditorBox.TextArea.TextView.ScrollOffsetChanged += OnScrollOffsetChanged;

        _foldingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _foldingTimer.Tick += OnFoldingTimerTick;
        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        _hoverTimer.Tick += OnHoverTimerTick;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        // 主题色在构造期就写一次：离屏渲染、或宿主把控件放进一个还没 Loaded 的容器时，
        // Loaded 事件不会来，只靠 ApplyTheme 会让着色停在 xshd 的兜底色上。
        SyntaxHighlightingTheme.Apply(_highlighting, this);

        UpdatePlaceholder();
    }

    public event EventHandler<CaretPosition>? CaretPositionChanged;

    public event EventHandler<DocumentChangeEventArgs>? DocumentChanged;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public bool WordWrap
    {
        get => (bool)GetValue(WordWrapProperty);
        set => SetValue(WordWrapProperty, value);
    }

    public bool ShowLineNumbers
    {
        get => (bool)GetValue(ShowLineNumbersProperty);
        set => SetValue(ShowLineNumbersProperty, value);
    }

    /// <summary>制表符宽度（空格数）；取值由 <c>MainViewModel</c> 夹到 1..8。</summary>
    public int TabSize
    {
        get => (int)GetValue(TabSizeProperty);
        set => SetValue(TabSizeProperty, value);
    }

    /// <summary>按 Tab 是否插入空格而不是制表符。</summary>
    public bool UseSpaces
    {
        get => (bool)GetValue(UseSpacesProperty);
        set => SetValue(UseSpacesProperty, value);
    }

    /// <summary>光标所在行的淡色底。</summary>
    public bool HighlightCurrentLine
    {
        get => (bool)GetValue(HighlightCurrentLineProperty);
        set => SetValue(HighlightCurrentLineProperty, value);
    }

    /// <summary>把空格与制表符显示成可见符号。</summary>
    public bool ShowWhitespace
    {
        get => (bool)GetValue(ShowWhitespaceProperty);
        set => SetValue(ShowWhitespaceProperty, value);
    }

    /// <summary>在每级缩进处画竖线。</summary>
    public bool IndentGuides
    {
        get => (bool)GetValue(IndentGuidesProperty);
        set => SetValue(IndentGuidesProperty, value);
    }

    /// <summary>输入开括号时自动补闭括号。</summary>
    public bool AutoCloseBrackets
    {
        get => (bool)GetValue(AutoCloseBracketsProperty);
        set => SetValue(AutoCloseBracketsProperty, value);
    }

    public QueryDocument? Document
    {
        get => (QueryDocument?)GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    /// <summary>语义分析用的编译选项；由页签按头部引用与已还原的 NuGet 路径下发。</summary>
    public CompileOptions? SnapshotOptions
    {
        get => (CompileOptions?)GetValue(SnapshotOptionsProperty);
        set => SetValue(SnapshotOptionsProperty, value);
    }

    public ISemanticService? SemanticService
    {
        get => (ISemanticService?)GetValue(SemanticServiceProperty);
        set => SetValue(SemanticServiceProperty, value);
    }

    public ObservableCollection<int>? Breakpoints
    {
        get => (ObservableCollection<int>?)GetValue(BreakpointsProperty);
        set => SetValue(BreakpointsProperty, value);
    }

    public ObservableCollection<int>? DisabledBreakpoints
    {
        get => (ObservableCollection<int>?)GetValue(DisabledBreakpointsProperty);
        set => SetValue(DisabledBreakpointsProperty, value);
    }

    public ObservableCollection<int>? VerifiedBreakpoints
    {
        get => (ObservableCollection<int>?)GetValue(VerifiedBreakpointsProperty);
        set => SetValue(VerifiedBreakpointsProperty, value);
    }

    public int ExecutionLine
    {
        get => (int)GetValue(ExecutionLineProperty);
        set => SetValue(ExecutionLineProperty, value);
    }

    public int NavigationLine
    {
        get => (int)GetValue(NavigationLineProperty);
        set => SetValue(NavigationLineProperty, value);
    }

    public double EditorFontSize
    {
        get => (double)GetValue(EditorFontSizeProperty);
        set => SetValue(EditorFontSizeProperty, value);
    }

    public IAiInlineCompletion? AiCompletion
    {
        get => (IAiInlineCompletion?)GetValue(AiCompletionProperty);
        set => SetValue(AiCompletionProperty, value);
    }

}
