using System.Collections.ObjectModel;
using System.Collections.Specialized;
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
using ICSharpCode.AvalonEdit.Search;
using Lp.Abstractions.Ai;
using Lp.Abstractions.Execution;
using Lp.Abstractions.Semantic;
using Lp.Core.Queries;
using Lp.UI.Dialogs;
using Lp.UI.Localization;
using Lp.UI.Themes;

namespace Lp.UI.Editor;

public readonly record struct CaretPosition(int Line, int Column);

public partial class CodeEditor : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(CodeEditor),
        new FrameworkPropertyMetadata(
            string.Empty,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnTextPropertyChanged));

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder),
        typeof(string),
        typeof(CodeEditor),
        new PropertyMetadata(string.Empty, OnPlaceholderChanged));

    public static readonly DependencyProperty WordWrapProperty = DependencyProperty.Register(
        nameof(WordWrap),
        typeof(bool),
        typeof(CodeEditor),
        new PropertyMetadata(false, OnWordWrapChanged));

    public static readonly DependencyProperty ShowLineNumbersProperty = DependencyProperty.Register(
        nameof(ShowLineNumbers),
        typeof(bool),
        typeof(CodeEditor),
        new PropertyMetadata(true, OnShowLineNumbersChanged));

    public static readonly DependencyProperty DocumentProperty = DependencyProperty.Register(
        nameof(Document),
        typeof(QueryDocument),
        typeof(CodeEditor),
        new PropertyMetadata(null, OnDocumentPropertyChanged));

    public static readonly DependencyProperty SemanticServiceProperty = DependencyProperty.Register(
        nameof(SemanticService),
        typeof(ISemanticService),
        typeof(CodeEditor),
        new PropertyMetadata(null, OnSemanticServiceChanged));

    public static readonly DependencyProperty BreakpointsProperty = DependencyProperty.Register(
        nameof(Breakpoints),
        typeof(ObservableCollection<int>),
        typeof(CodeEditor),
        new PropertyMetadata(null, OnBreakpointsChanged));

    public static readonly DependencyProperty VerifiedBreakpointsProperty = DependencyProperty.Register(
        nameof(VerifiedBreakpoints),
        typeof(ObservableCollection<int>),
        typeof(CodeEditor),
        new PropertyMetadata(null, OnBreakpointsChanged));

    public static readonly DependencyProperty ExecutionLineProperty = DependencyProperty.Register(
        nameof(ExecutionLine),
        typeof(int),
        typeof(CodeEditor),
        new PropertyMetadata(0, OnExecutionLineChanged));

    /// <summary>请求导航到某行（双击调用栈帧等）；只移动光标与视口，不改执行行标记。</summary>
    public static readonly DependencyProperty NavigationLineProperty = DependencyProperty.Register(
        nameof(NavigationLine),
        typeof(int),
        typeof(CodeEditor),
        new PropertyMetadata(0, OnNavigationLineChanged));

    /// <summary>编辑器字号：视图菜单里增减字号时由 <see cref="MainViewModel"/> 统一下发。</summary>
    public static readonly DependencyProperty EditorFontSizeProperty = DependencyProperty.Register(
        nameof(EditorFontSize),
        typeof(double),
        typeof(CodeEditor),
        new PropertyMetadata(13.0, OnEditorFontSizeChanged));

    public static KeyGesture CompletionGesture { get; } = new(Key.Space, ModifierKeys.Control);

    public static KeyGesture FormatGesture { get; } = new(Key.F, ModifierKeys.Control | ModifierKeys.Shift);

    public static KeyGesture RenameGesture { get; } = new(Key.F2);

    private readonly BreakpointMargin _breakpointMargin;
    private readonly BraceFoldingStrategy _foldingStrategy = new();
    private readonly DispatcherTimer _foldingTimer;
    private readonly DispatcherTimer _hoverTimer;
    private readonly TextMarkerService _markerService;
    private readonly SpanHighlightColorizer _spanHighlight;
    private readonly SpanHighlightColorizer _parameterHighlight;
    private readonly LinkSpanColorizer _navigationLink;
    private readonly CompletionController _completion;
    private readonly DispatcherTimer _completionTimer;
    private readonly ParameterHintController _parameterHint;
    private readonly DispatcherTimer _parameterTimer;
    private readonly IHighlightingDefinition _highlighting;
    private readonly QuickInfoPopup _quickInfo = new();
    private readonly SearchPanel _searchPanel;
    private readonly CodeContextIndex _contextIndex;
    private FoldingManager? _foldingManager;
    private CancellationTokenSource? _diagnosticsCts;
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
        EditorBox.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        EditorBox.Document.Changed += OnTextDocumentChanged;
        EditorBox.PreviewKeyDown += OnPreviewKeyDown;
        EditorBox.PreviewKeyUp += OnPreviewKeyUp;
        EditorBox.PreviewMouseLeftButtonDown += OnEditorPreviewMouseDown;
        EditorBox.MouseMove += OnEditorMouseMove;
        EditorBox.MouseLeave += OnEditorMouseLeave;

        _searchPanel = SearchPanel.Install(EditorBox);
        _searchPanel.Localization = new SearchPanelLocalization();
        _contextIndex = new CodeContextIndex(EditorBox.Document);
        _markerService = new TextMarkerService(EditorBox);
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

    public QueryDocument? Document
    {
        get => (QueryDocument?)GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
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

    public void FocusEditor() => EditorBox.Focus();

    /// <summary>当前光标行号（从 1 开始），供“转到行”对话框预填。</summary>
    public int CaretLine => EditorBox.TextArea.Caret.Line;

    /// <summary>当前选区快照；无选区时返回 null。行列为 1 基，偏移量为 0 基。</summary>
    public AiEditorSelection? GetAiSelection()
    {
        var length = EditorBox.SelectionLength;
        if (length <= 0)
        {
            return null;
        }

        var offset = EditorBox.SelectionStart;
        var start = EditorBox.Document.GetLocation(offset);
        var end = EditorBox.Document.GetLocation(offset + length);
        return new AiEditorSelection(
            EditorBox.SelectedText,
            start.Line,
            start.Column,
            end.Line,
            end.Column,
            offset,
            length);
    }

    // ---- 菜单动作：由 MainWindow 的菜单点击转发到这里 ----

    public void UndoEdit() => EditorBox.Undo();

    public void RedoEdit() => EditorBox.Redo();

    public void CutSelection() => EditorBox.Cut();

    public void CopySelection() => EditorBox.Copy();

    public void PasteFromClipboard() => EditorBox.Paste();

    public void SelectAllText() => EditorBox.SelectAll();

    /// <summary>打开 AvalonEdit 自带的查找条（Ctrl+F 的同一个面板）；已打开时把焦点送回输入框。</summary>
    public void OpenFind()
    {
        _searchPanel.Open();
        _searchPanel.Reactivate();
    }

    public void CloseFind() => _searchPanel.Close();

    public void FindNextMatch() => _searchPanel.FindNext();

    public void FindPreviousMatch() => _searchPanel.FindPrevious();

    /// <summary>切换选中行的行注释；无选区时作用于光标所在行。</summary>
    public void ToggleCommentSelection() =>
        ApplyOperation(EditorTextOperations.ToggleComment(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength));

    public void CommentSelection() =>
        ApplyOperation(EditorTextOperations.SetComment(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength,
            comment: true));

    public void UncommentSelection() =>
        ApplyOperation(EditorTextOperations.SetComment(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength,
            comment: false));

    public void DuplicateSelectedLines() =>
        ApplyOperation(EditorTextOperations.DuplicateLines(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength));

    public void MoveSelectedLines(int direction) =>
        ApplyOperation(EditorTextOperations.MoveLines(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength,
            direction));

    /// <summary>在光标行切换断点（与编辑器左侧边栏点击一致）。</summary>
    public void ToggleBreakpointAtCaret() => ToggleBreakpoint(EditorBox.TextArea.Caret.Line);

    /// <summary>弹出“转到行”输入框；复用重命名对话框的输入框，避免为一次输入再写窗口。</summary>
    public void PromptGoToLine()
    {
        var localizer = LocalizationHub.Current;
        var dialog = new RenameDialog(
            CaretLine.ToString(),
            localizer?["Menu.Navigate.GoToLine"] ?? "Go to line",
            localizer?["Dialog.GoToLine.Prompt"] ?? "Line number:")
        {
            Owner = Window.GetWindow(this),
        };

        if (dialog.ShowDialog() == true && int.TryParse(dialog.NewName, out var line))
        {
            GoToLine(line);
        }
    }

    /// <summary>菜单里展示的编辑快捷键：编辑器有焦点时才生效，避免抢走其他控件的按键。</summary>
    private static bool MenuShortcutMatches(KeyEventArgs e) => e.Key switch
    {
        Key.G or Key.D or Key.OemQuestion or Key.Divide => Keyboard.Modifiers == ModifierKeys.Control,
        Key.Up or Key.Down => Keyboard.Modifiers == ModifierKeys.Alt,
        _ => false,
    };

    private void ApplyMenuShortcut(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.G when Keyboard.Modifiers == ModifierKeys.Control:
                PromptGoToLine();
                break;
            case Key.OemQuestion or Key.Divide when Keyboard.Modifiers == ModifierKeys.Control:
                ToggleCommentSelection();
                break;
            case Key.D when Keyboard.Modifiers == ModifierKeys.Control:
                DuplicateSelectedLines();
                break;
            case Key.Up when Keyboard.Modifiers == ModifierKeys.Alt:
                MoveSelectedLines(-1);
                break;
            case Key.Down when Keyboard.Modifiers == ModifierKeys.Alt:
                MoveSelectedLines(1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void ApplyOperation(TextOperationResult result)
    {
        var document = EditorBox.Document;
        document.UndoStack.StartUndoGroup();
        try
        {
            if (!string.Equals(document.Text, result.Text, StringComparison.Ordinal))
            {
                document.Text = result.Text;
            }
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        EditorBox.Select(
            Math.Clamp(result.SelectionStart, 0, document.TextLength),
            Math.Clamp(result.SelectionLength, 0, document.TextLength));
        EditorBox.Focus();
    }

    /// <summary>把光标与视口移到指定行（1 基），用于调用栈/断点跳转。</summary>
    public void GoToLine(int line)
    {
        var document = EditorBox.Document;
        if (line < 1 || line > document.LineCount)
        {
            return;
        }

        var textLine = document.GetLineByNumber(line);
        EditorBox.Select(textLine.Offset, 0);
        EditorBox.ScrollToLine(line);
        var current = EditorBox.VerticalOffset;
        EditorBox.ScrollToVerticalOffset(Math.Max(0, current - (EditorBox.ViewportHeight / 3)));
        EditorBox.TextArea.Caret.BringCaretToView();
        EditorBox.Focus();
    }

    /// <summary>
    /// 显式请求补全（Ctrl+Space）：按上下文的目标类型重排候选。
    /// </summary>
    /// <remarks>
    /// 弹窗已经打开时先关再开："我按了第二次"意味着"把完整列表还给我"——
    /// 若什么都不做，用户就得多按一次 Esc 才能回到未过滤状态。
    /// </remarks>
    public void ShowCompletion()
    {
        _suppressAutoCompletion = false;
        _completion.Close();
        _parameterHint.Hide();
        _ = _completion.OpenAsync(CompletionMode.Context);
    }

    /// <summary>
    /// 转到定义（F12 / Ctrl+点击）：当前查询里的符号跳过去并选中；引用程序集里的符号弹出声明窗口。
    /// </summary>
    /// <remarks>
    /// 【为什么两种情况差别这么大】源码能跳就跳——让用户看到真实的那份代码，比另开一个"展示用"的副本更可信；
    /// 元数据没有源码可跳，只能生成声明骨架。把两者做成同一个动作，用户按 F12 时不必先想"这个有没有源码"。
    /// </remarks>
    public async Task GoToDefinitionAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        // 跳转是"我要离开这里"的信号：两只浮层留在原地只会挡住目标位置。
        _completion.Close();
        _parameterHint.Hide();
        ClearNavigationAffordance();

        var snapshot = Snapshot;
        DefinitionResult result;
        try
        {
            result = await service.GetDefinitionAsync(snapshot, EditorBox.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 语言服务出错不能影响输入；这里也不弹提示，避免打断正在打字的人。
            return;
        }

        if (result.IsEmpty)
        {
            return;
        }

        if (result.Kind == DefinitionKind.Source)
        {
            GoToSpan(result.Range);
            return;
        }

        // 声明窗口里的"再往下看一层"沿用同一个快照：锚点键是在这份编译里生成的，
        // 换一份编译去解析没有意义（引用集合不同，可能根本找不到那个符号）。
        var dialog = new DeclarationDialog(
            result,
            (declarationId, token) => service.DescribeDeclarationAsync(snapshot, declarationId, token))
        {
            Owner = Window.GetWindow(this),
        };

        dialog.ShowDialog();
    }

    /// <summary>选中并滚动到指定区间；选中态本身就是"你要找的就是这里"的提示。</summary>
    private void GoToSpan(SourceRange range)
    {
        var document = EditorBox.Document;
        var start = Math.Clamp(range.Start, 0, document.TextLength);
        var length = Math.Clamp(range.Length, 0, document.TextLength - start);

        // 旧的 Syntax 高亮是"上一个目标"，跳转后继续留着会让人以为是这次的结果。
        ClearSpanHighlight();

        EditorBox.Select(start, length);
        EditorBox.CaretOffset = start;
        if (document.LineCount > 0)
        {
            EditorBox.ScrollToLine(document.GetLineByOffset(start).LineNumber);
        }

        EditorBox.Focus();
    }

    /// <summary>
    /// 高亮源码区间并滚动到可见处（不移动插入符、不抢焦点，避免打断"在结果区浏览、在编辑器对照"的操作流）。
    /// </summary>
    public void HighlightSpan(int start, int length, bool scrollIntoView = true)
    {
        var document = EditorBox.Document;
        start = Math.Clamp(start, 0, document.TextLength);
        length = Math.Clamp(length, 0, document.TextLength - start);
        if (length <= 0)
        {
            ClearSpanHighlight();
            return;
        }

        _spanHighlight.Set(start, length);
        if (scrollIntoView)
        {
            EnsureVisible(start);
        }
    }

    public void ClearSpanHighlight() => _spanHighlight.Clear();

    /// <summary>当前是否有区间高亮（供自动化验收断言，不参与业务逻辑）。</summary>
    public bool HasSpanHighlight => _spanHighlight.IsActive;

    /// <summary>把参数提示的"当前实参"同步到编辑器里的底色高亮。</summary>
    /// <remarks>
    /// 插入符停在实参里不动时也要能看见"它属于哪一个参数"——浮层说"这里是第 2 位"，
    /// 代码里却没有对应标记时，用户得自己数字符找位置。空区间（刚敲完逗号）不画：
    /// 那时圈出任何范围都是错的。
    /// </remarks>
    private void SyncParameterHighlight() => HighlightParameterArgument(_parameterHint.ActiveArgument);

    /// <summary>高亮"当前正在填的实参"；空区间等同清除。自动化验收与离屏渲染也走这里。</summary>
    public void HighlightParameterArgument(SourceRange range)
    {
        if (range.IsEmpty)
        {
            _parameterHighlight.Clear();
            return;
        }

        _parameterHighlight.Set(range.Start, range.Length);
    }

    /// <summary>当前是否有实参区间高亮（供自动化验收断言，不参与业务逻辑）。</summary>
    public bool HasParameterHighlight => _parameterHighlight.IsActive;

    // ---- 可跳转提示（Ctrl + 悬停） ----

    /// <summary>当前是否有"可跳转"下划线（供自动化验收断言，不参与业务逻辑）。</summary>
    public bool HasNavigationAffordance => _navigationLink.IsActive;

    /// <summary>
    /// 更新"按住 Ctrl 悬停在可跳转片段上"的提示：指针变手型 + 下划线 + 极淡底色。
    /// </summary>
    /// <remarks>
    /// 【为什么需要这个提示】<c>Ctrl+点击</c> 是本项目"看定义"的主手势（与 dnSpy / VS 一致），
    /// 但它是**隐形的**：光看代码没有任何线索告诉你"这里按下去会跳"。dnSpy 用固定蓝色超链接解决，
    /// 代价是整屏代码都被染成链接色；这里改成"按住 Ctrl 才亮"，平时保持代码原貌。
    /// <para>
    /// 【为什么不问语义服务"这里有没有定义"】每次鼠标移动都建一次语义模型是不可能的（每秒几十次）。
    /// 这里只做启发式：标识符 → 给提示。真的按下去时如果没定义，什么也不会发生——
    /// 这比"提示了能点、结果点不动"的差别小得多，因为后者也需要用户先按一次才知道。
    /// </para>
    /// </remarks>
    private void UpdateNavigationAffordance(Point point)
    {
        if (SemanticService is null || Keyboard.Modifiers != ModifierKeys.Control)
        {
            ClearNavigationAffordance();
            return;
        }

        var position = EditorBox.GetPositionFromPoint(point);
        if (position is null)
        {
            ClearNavigationAffordance();
            return;
        }

        var offset = EditorBox.Document.GetOffset(position.Value.Location);

        // 注释与字符串里的字不是"能跳过去的东西"，给下划线等于骗人。
        if (_contextIndex.IsInCommentOrString(offset))
        {
            ClearNavigationAffordance();
            return;
        }

        // 按行取文本：WordSpan 只在同一行内找词，没必要为每次鼠标移动复制整篇文本。
        var line = EditorBox.Document.GetLineByOffset(offset);
        var span = WordSpan.At(EditorBox.Document.GetText(line.Offset, line.Length), offset - line.Offset);
        ShowNavigationAffordance(span.IsEmpty ? span : new SourceRange(span.Start + line.Offset, span.Length));
    }

    /// <summary>给指定区间加"可跳转"提示；空区间等同清除。</summary>
    /// <remarks>公开是为了离屏渲染与自动化验收：鼠标路径也走这里，两者看到的一定是同一版。</remarks>
    public void ShowNavigationAffordance(SourceRange span)
    {
        if (span.IsEmpty)
        {
            ClearNavigationAffordance();
            return;
        }

        _navigationLink.Set(span.Start, span.Length);
        EditorBox.TextArea.Cursor = Cursors.Hand;
    }

    public void ClearNavigationAffordance()
    {
        _navigationLink.Clear();
        EditorBox.TextArea.Cursor = Cursors.IBeam;
    }

    /// <summary>Ctrl 按下/松开不产生 <c>MouseMove</c>，但提示要立刻出现/消失：用最后已知的鼠标位置重算一次。</summary>
    private void RefreshNavigationAffordance()
    {
        if (!_hoverKnown)
        {
            return;
        }

        UpdateNavigationAffordance(_hoverPoint);
    }

    /// <summary>区间起点不在视口内才滚动，否则每次选中都跳一下会把眼睛晃花。</summary>
    private void EnsureVisible(int offset)
    {
        var document = EditorBox.Document;
        if (document.LineCount == 0)
        {
            return;
        }

        var line = document.GetLineByOffset(Math.Clamp(offset, 0, document.TextLength));
        var textView = EditorBox.TextArea.TextView;
        var lineNumber = line.LineNumber;

        if (textView.VisualLinesValid)
        {
            var visible = textView.VisualLines.Any(
                visualLine => visualLine.FirstDocumentLine.LineNumber <= lineNumber &&
                              lineNumber <= visualLine.LastDocumentLine.LineNumber);
            if (visible)
            {
                return;
            }
        }

        EditorBox.ScrollToLine(lineNumber);
        var current = EditorBox.VerticalOffset;
        EditorBox.ScrollToVerticalOffset(Math.Max(0, current - (EditorBox.ViewportHeight / 3)));
    }

    public async Task FormatAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        IReadOnlyList<TextEdit> edits;
        try
        {
            edits = await service.FormatAsync(Snapshot, CancellationToken.None);
        }
        catch (Exception)
        {
            return;
        }

        ApplyEdits(edits);
    }

    public async Task RenameAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        var dialog = new RenameDialog(EditorBox.SelectedText) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        RenameResult result;
        try
        {
            result = await service.RenameAsync(
                Snapshot,
                EditorBox.CaretOffset,
                dialog.NewName,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lp", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!result.Success)
        {
            MessageBox.Show(
                result.ErrorMessage ?? LocalizationHub.Current?["Editor.RenameFailed"] ?? "Rename failed.",
                "Lp",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        ApplyEdits(result.Edits);
    }

    private DocumentSnapshot Snapshot =>
        _snapshot ??= new DocumentSnapshot(
            (Document ?? QueryDocument.Parse(EditorBox.Text)).WithCode(EditorBox.Text));

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        if (editor._updating)
        {
            return;
        }

        var text = e.NewValue as string ?? string.Empty;
        editor._updating = true;
        if (!string.Equals(editor.EditorBox.Text, text, StringComparison.Ordinal))
        {
            editor.EditorBox.Text = text;
        }

        editor._updating = false;
        editor._snapshot = null;
        editor.UpdatePlaceholder();
        editor.ScheduleFolding();
        editor.ScheduleDiagnostics();
    }

    private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).UpdatePlaceholder();

    private static void OnWordWrapChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        var wrap = (bool)e.NewValue;
        editor.EditorBox.WordWrap = wrap;
        editor.EditorBox.HorizontalScrollBarVisibility = wrap
            ? ScrollBarVisibility.Disabled
            : ScrollBarVisibility.Auto;
    }

    private static void OnShowLineNumbersChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).EditorBox.ShowLineNumbers = (bool)e.NewValue;

    private static void OnDocumentPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        editor._snapshot = null;
        editor.ClearSpanHighlight();
        editor.ScheduleDiagnostics();
    }

    private static void OnSemanticServiceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        editor._snapshot = null;
        editor.ScheduleDiagnostics();
    }

    private static void OnBreakpointsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= editor.OnBreakpointsCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection && editor.IsLoaded)
        {
            // 未加载时不订阅：控件已卸载但 DataContext 仍指向旧页签时，
            // 集合事件会让页签一直持有编辑器，直到下次 Loaded/Unloaded 才释放。
            newCollection.CollectionChanged += editor.OnBreakpointsCollectionChanged;
        }

        editor.SyncBreakpoints();
    }

    private static void OnExecutionLineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).ApplyExecutionLine((int)e.NewValue);

    private static void OnNavigationLineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var line = (int)e.NewValue;
        if (line > 0 && d is CodeEditor editor)
        {
            editor.GoToLine(line);
        }
    }

    private static void OnEditorFontSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).EditorBox.FontSize = (double)e.NewValue;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _foldingManager ??= FoldingManager.Install(EditorBox.TextArea);
        UpdateFoldings();
        ThemeManager.ThemeChanged -= OnThemeChanged;
        ThemeManager.ThemeChanged += OnThemeChanged;
        ApplyTheme();
        if (Breakpoints is INotifyCollectionChanged breakpoints)
        {
            breakpoints.CollectionChanged -= OnBreakpointsCollectionChanged;
            breakpoints.CollectionChanged += OnBreakpointsCollectionChanged;
        }

        // VerifiedBreakpoints 在绑定发生时控件可能还没 Loaded（DP 回调里订阅被跳过），
        // Loaded 必须把两个集合都补订齐——否则调试器回填验证结果后边栏不刷新，
        // 已验证断点一直显示空心圈。
        if (VerifiedBreakpoints is INotifyCollectionChanged verified)
        {
            verified.CollectionChanged -= OnBreakpointsCollectionChanged;
            verified.CollectionChanged += OnBreakpointsCollectionChanged;
        }

        SyncBreakpoints();
        ApplyExecutionLine(ExecutionLine);
        ScheduleDiagnostics();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ThemeManager.ThemeChanged -= OnThemeChanged;
        if (Breakpoints is INotifyCollectionChanged breakpoints)
        {
            breakpoints.CollectionChanged -= OnBreakpointsCollectionChanged;
        }

        if (VerifiedBreakpoints is INotifyCollectionChanged verified)
        {
            verified.CollectionChanged -= OnBreakpointsCollectionChanged;
        }

        _foldingTimer.Stop();
        _hoverTimer.Stop();
        _diagnosticsCts?.Cancel();
        _quickInfo.Shutdown();
        _completionTimer.Stop();
        _completion.Shutdown();
        _parameterTimer.Stop();
        _parameterHint.Shutdown();
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        _snapshot = null;
        UpdatePlaceholder();
        ScheduleFolding();

        if (_updating)
        {
            return;
        }

        _updating = true;
        SetCurrentValue(TextProperty, EditorBox.Text);
        _updating = false;
        ScheduleDiagnostics();
    }

    private void OnTextDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        // 区间是绝对偏移，编辑后必然失准，宁可清掉也不要指错地方。
        _spanHighlight.Clear();
        _parameterHighlight.Clear();
        _navigationLink.Clear();
        DocumentChanged?.Invoke(this, e);
        if (_updating)
        {
            return;
        }

        _completion.RefreshMatch();
        ScheduleParameterHint();

        var inserted = e.InsertedText.Text;
        var isSingleChar = e.RemovalLength == 0 && inserted.Length == 1;
        var character = isSingleChar ? inserted[0] : '\0';

        if (isSingleChar && character == '.')
        {
            // 点号是一眼可见的"我要成员列表"信号，立刻弹，不等防抖。
            _completionTimer.Stop();
            Dispatcher.BeginInvoke(() => _ = _completion.OpenAsync(), DispatcherPriority.Background);
            return;
        }

        if (!isSingleChar || !IsIdentifierChar(character))
        {
            _completionTimer.Stop();
            _suppressAutoCompletion = false;
            return;
        }

        if (character == '@' || _completion.IsOpen || _suppressAutoCompletion)
        {
            return;
        }

        // 打字自动弹窗走 120ms 防抖：连续输入时只在词首问一次语义服务。
        _completionTimer.Stop();
        _completionTimer.Start();
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_' || value == '@';

    private void OnCompletionTimerTick(object? sender, EventArgs e)
    {
        _completionTimer.Stop();
        if (_completion.IsOpen || EditorBox.IsReadOnly)
        {
            return;
        }

        // 注释/字符串里打字不打扰；显式 Ctrl+Space 仍然可以（那时由语义服务给空结果兜底）。
        if (_contextIndex.IsInCommentOrString(EditorBox.CaretOffset))
        {
            return;
        }

        _ = _completion.OpenAsync();
    }

    /// <summary>把语义服务的补全结果交给控制器；没有语言服务时返回空表（弹窗不会出现）。</summary>
    private async Task<IReadOnlyList<CompletionItem>> FetchCompletionsAsync(
        int caret,
        CompletionMode mode,
        CancellationToken cancellationToken)
    {
        var service = SemanticService;
        if (service is null)
        {
            return Array.Empty<CompletionItem>();
        }

        try
        {
            return await service.GetCompletionsAsync(Snapshot, caret, cancellationToken, mode).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<CompletionItem>();
        }
        catch (Exception)
        {
            // 语言服务挂了不能影响输入。
            return Array.Empty<CompletionItem>();
        }
    }

    /// <summary>
    /// 参数提示的防抖调度：<c>(</c>、<c>,</c>、实参里的标识符、插入符移动都会走这里。
    /// </summary>
    /// <remarks>
    /// 140 ms 比补全的 120 ms 稍长：补全先弹是常态（用户先选名字再填参），
    /// 提示晚一点出现能避开"补全刚弹出、参数提示立刻把它挤开"的抖动。
    /// </remarks>
    private void ScheduleParameterHint()
    {
        if (_updating)
        {
            return;
        }

        _parameterTimer.Stop();
        _parameterTimer.Start();
    }

    private void OnParameterTimerTick(object? sender, EventArgs e)
    {
        _parameterTimer.Stop();

        // 补全弹窗在时让位：两只浮层同时挂在插入符下方会互相遮挡。
        if (_completion.IsOpen || EditorBox.IsReadOnly)
        {
            _parameterHint.Hide();
            return;
        }

        if (_contextIndex.IsInCommentOrString(EditorBox.CaretOffset))
        {
            _parameterHint.Hide();
            return;
        }

        _ = _parameterHint.RefreshAsync();
    }

    /// <summary>取参数提示；没有语言服务或服务出错时返回空表（浮层不出现）。</summary>
    private async Task<SignatureHelp> FetchSignatureHelpAsync(int caret, CancellationToken cancellationToken)
    {
        var service = SemanticService;
        if (service is null)
        {
            return SignatureHelp.Empty;
        }

        try
        {
            return await service.GetSignatureHelpAsync(Snapshot, caret, cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return SignatureHelp.Empty;
        }
        catch (Exception)
        {
            return SignatureHelp.Empty;
        }
    }

    /// <summary>滚动时收起参数提示：浮层相对 TextView 定位，滚动后就会跑到错误的行上。</summary>
    /// <summary>
    /// 滚动后两只覆盖层都要收：参数提示是相对 TextView 定位的浮层（会悬在错位置）；
    /// "可跳转"下划线是按绝对偏移画的，滚过一屏之后指针底下的已经不是那段文字了。
    /// </summary>
    private void OnScrollOffsetChanged(object? sender, EventArgs e)
    {
        _parameterHint.Hide();
        ClearNavigationAffordance();
        // 快速信息浮层同样锚在 TextView 上：滚过一屏后它指向的已经不是光标下那个词了。
        CloseQuickInfo();
    }

    private void OnBreakpointsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncBreakpoints();

    private void SyncBreakpoints()
    {
        IEnumerable<int> lines = (IEnumerable<int>?)Breakpoints ?? Array.Empty<int>();
        _breakpointMargin.SetBreakpoints(lines, VerifiedBreakpoints);
    }

    private void OnBreakpointLineClicked(object? sender, int line)
    {
        EditorBox.TextArea.Caret.Line = line;
        ToggleBreakpoint(line);
    }

    public void ToggleBreakpoint(int line)
    {
        if (line < 1 || line > EditorBox.Document.LineCount || Breakpoints is not { } breakpoints)
        {
            return;
        }

        var existing = breakpoints.IndexOf(line);
        if (existing >= 0)
        {
            breakpoints.RemoveAt(existing);
            return;
        }

        // 空行没有可执行代码，调试器永远不会命中它，直接拒绝下断点。
        var documentLine = EditorBox.Document.GetLineByNumber(line);
        if (string.IsNullOrWhiteSpace(EditorBox.Document.GetText(documentLine.Offset, documentLine.Length)))
        {
            return;
        }

        var index = 0;
        while (index < breakpoints.Count && breakpoints[index] < line)
        {
            index++;
        }

        breakpoints.Insert(index, line);
    }

    private void ApplyExecutionLine(int line)
    {
        _markerService.RemoveAll(marker => marker.MarkerType == TextMarkerType.ExecutionLine);
        if (line < 1 || line > EditorBox.Document.LineCount)
        {
            return;
        }

        var documentLine = EditorBox.Document.GetLineByNumber(line);
        EditorBox.ScrollToLine(line);
        if (documentLine.Offset >= EditorBox.Document.TextLength)
        {
            return;
        }

        var length = Math.Min(Math.Max(1, documentLine.Length), EditorBox.Document.TextLength - documentLine.Offset);
        _markerService.Create(documentLine.Offset, length, TextMarkerType.ExecutionLine);
    }

    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        var caret = EditorBox.TextArea.Caret;
        CaretPositionChanged?.Invoke(this, new CaretPosition(Math.Max(1, caret.Line), Math.Max(1, caret.Column)));

        // 方向键/鼠标把插入符移到另一个实参上时，提示要跟着换参数。
        ScheduleParameterHint();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl 本身也是一次"悬停状态变化"：按住的那一刻提示要亮，松开要灭。
        // 这个键不参与下面的手势分发，处理完直接返回。
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            RefreshNavigationAffordance();
            return;
        }

        if (CompletionGesture.Matches(this, e))
        {
            e.Handled = true;
            ShowCompletion();
        }
        else if (TryMoveSignature(e))
        {
            // 已由参数提示接管，不再往下走。
        }
        else if (MenuShortcutMatches(e))
        {
            ApplyMenuShortcut(e);
        }
        else if (e.Key == Key.Escape)
        {
            // 用户按 Esc 就是"别烦我"：这个词剩下的部分不再自动弹，换词/换行后才恢复。
            _suppressAutoCompletion = true;
            _parameterTimer.Stop();
            _parameterHint.Hide();
        }
        else if (FormatGesture.Matches(this, e))
        {
            e.Handled = true;
            _ = FormatAsync();
        }
        else if (RenameGesture.Matches(this, e))
        {
            e.Handled = true;
            _ = RenameAsync();
        }
        else if (e.Key == Key.F12 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _ = GoToDefinitionAsync();
        }
        else if (e.Key == Key.I && Keyboard.Modifiers == ModifierKeys.Control)
        {
            // VS 里 Ctrl+K, Ctrl+I 是"快速信息"；这里压成一个组合键，少一次按键。
            e.Handled = true;
            _ = ShowQuickInfoAsync();
        }
        else if (e.Key == Key.F9 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            ToggleBreakpoint(EditorBox.TextArea.Caret.Line);
        }
    }

    /// <summary>松开 Ctrl：提示立刻消失（否则会一直挂着，看上去像"选中了"）。</summary>
    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            RefreshNavigationAffordance();
        }
    }

    /// <summary>
    /// <c>↑/↓</c> 切换参数提示里的重载。
    /// </summary>
    /// <remarks>
    /// 补全列表打开时必须让位：那时 <c>↑/↓</c> 是"在候选名字里上下走"，抢过来会让补全完全不能选。
    /// 参数提示本身不抢焦点（Popup 是 <see cref="Popup.StaysOpen"/> 的独立窗口），按键照常落到编辑器，
    /// 所以这里必须显式 <c>Handled</c>，否则插入符会同时上下移动，浮层又会因位置变化而刷新。
    /// </remarks>
    private bool TryMoveSignature(KeyEventArgs e)
    {
        if (_completion.IsOpen || !_parameterHint.IsOpen)
        {
            return false;
        }

        var delta = e.Key switch
        {
            Key.Up => -1,
            Key.Down => 1,
            _ => 0,
        };

        if (delta == 0 || !_parameterHint.TryMove(delta))
        {
            return false;
        }

        e.Handled = true;
        return true;
    }

    /// <summary>Ctrl+点击：dnSpy / VS 里最顺手的"看定义"手势，比记 F12 更自然。</summary>
    /// <remarks>
    /// 必须吃掉这次按下事件，否则 AvalonEdit 会接着执行"开始新的文本选择"，
    /// 刚跳过去的选中区间立刻被拖拽状态覆盖。
    /// </remarks>
    private void OnEditorPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || SemanticService is null)
        {
            return;
        }

        var position = EditorBox.GetPositionFromPoint(e.GetPosition(EditorBox));
        if (position is null)
        {
            return;
        }

        EditorBox.CaretOffset = EditorBox.Document.GetOffset(position.Value.Location);
        e.Handled = true;
        _ = GoToDefinitionAsync();
    }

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

    private void ScheduleDiagnostics()
    {
        _diagnosticsCts?.Cancel();
        _diagnosticsCts?.Dispose();
        _diagnosticsCts = null;

        var service = SemanticService;
        if (service is null)
        {
            _markerService.RemoveAll(marker => IsDiagnostic(marker.MarkerType));
            return;
        }

        var cts = new CancellationTokenSource();
        _diagnosticsCts = cts;
        _ = RunDiagnosticsAsync(service, cts);
    }

    private async Task RunDiagnosticsAsync(ISemanticService service, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(350, cts.Token);
            var snapshot = Snapshot;
            if (snapshot.Document.Code.Length == 0)
            {
                _markerService.RemoveAll(marker => IsDiagnostic(marker.MarkerType));
                return;
            }

            var diagnostics = await service.GetDiagnosticsAsync(snapshot, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            _markerService.RemoveAll(marker => IsDiagnostic(marker.MarkerType));
            foreach (var diagnostic in diagnostics)
            {
                ApplyDiagnostic(diagnostic);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // 语言服务失败不能影响输入。
        }
    }

    private void ApplyDiagnostic(DiagnosticInfo diagnostic)
    {
        var start = OffsetOf(diagnostic.StartLine, diagnostic.StartColumn);
        if (start < 0)
        {
            return;
        }

        var end = OffsetOf(diagnostic.EndLine, diagnostic.EndColumn);
        var length = end > start ? end - start : 1;
        if (start >= EditorBox.Document.TextLength)
        {
            return;
        }

        length = Math.Min(length, EditorBox.Document.TextLength - start);
        _markerService.Create(start, Math.Max(1, length), MapSeverity(diagnostic.Severity), diagnostic.Message);
    }

    private int OffsetOf(int lineNumber, int column)
    {
        var document = EditorBox.Document;
        if (document.LineCount == 0)
        {
            return -1;
        }

        var line = document.GetLineByNumber(Math.Clamp(lineNumber, 1, document.LineCount));
        return line.Offset + Math.Clamp(column - 1, 0, line.Length);
    }

    private static TextMarkerType MapSeverity(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Error => TextMarkerType.Error,
        DiagnosticSeverity.Warning => TextMarkerType.Warning,
        DiagnosticSeverity.Info => TextMarkerType.Info,
        _ => TextMarkerType.None,
    };

    private static bool IsDiagnostic(TextMarkerType markerType) =>
        markerType is TextMarkerType.Error or TextMarkerType.Warning or TextMarkerType.Info;

    private void ApplyEdits(IReadOnlyList<TextEdit> edits)
    {
        if (edits.Count == 0)
        {
            return;
        }

        var document = EditorBox.Document;
        var caret = EditorBox.CaretOffset;
        document.UndoStack.StartUndoGroup();
        try
        {
            foreach (var edit in edits.OrderByDescending(item => item.Start))
            {
                if (edit.Start < 0 || edit.Length < 0 || edit.Start + edit.Length > document.TextLength)
                {
                    continue;
                }

                document.Replace(edit.Start, edit.Length, edit.NewText);
            }
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        EditorBox.CaretOffset = Math.Clamp(caret, 0, document.TextLength);
    }

    private void ScheduleFolding()
    {
        _foldingTimer.Stop();
        _foldingTimer.Start();
    }

    private void OnFoldingTimerTick(object? sender, EventArgs e)
    {
        _foldingTimer.Stop();
        UpdateFoldings();
    }

    private void UpdateFoldings()
    {
        if (_foldingManager is null)
        {
            return;
        }

        _foldingStrategy.UpdateFoldings(_foldingManager, EditorBox.Document);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ApplyTheme);
            return;
        }

        ApplyTheme();
    }

    private void ApplyTheme()
    {
        if (TryFindResource("SelectionBrush") is Brush selection)
        {
            EditorBox.TextArea.SelectionBrush = selection;
        }

        if (TryFindResource("ForegroundBrush") is Brush caret)
        {
            EditorBox.TextArea.Caret.CaretBrush = caret;
        }

        if (TryFindResource("LineNumberBrush") is Brush lineNumber)
        {
            EditorBox.LineNumbersForeground = lineNumber;
        }

        // 着色器改的是颜色对象本身，已经生成的文字行不会自己重画，必须整块重绘。
        SyntaxHighlightingTheme.Apply(_highlighting, this);

        _markerService.Redraw();
        _spanHighlight.Invalidate();
        EditorBox.TextArea.TextView.Redraw();
    }

    private void UpdatePlaceholder() =>
        PlaceholderText.Visibility = string.IsNullOrEmpty(EditorBox.Text) ? Visibility.Visible : Visibility.Collapsed;
}
