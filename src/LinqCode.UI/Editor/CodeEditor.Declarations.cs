using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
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

public partial class CodeEditor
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

    /// <summary>一级缩进的空格数，同时也是制表符的显示宽度。</summary>
    public static readonly DependencyProperty TabSizeProperty = DependencyProperty.Register(
        nameof(TabSize),
        typeof(int),
        typeof(CodeEditor),
        new PropertyMetadata(4, OnTabSizeChanged));

    /// <summary>按 Tab 是否插入空格。</summary>
    public static readonly DependencyProperty UseSpacesProperty = DependencyProperty.Register(
        nameof(UseSpaces),
        typeof(bool),
        typeof(CodeEditor),
        new PropertyMetadata(true, OnUseSpacesChanged));

    /// <summary>光标所在行的淡色底。</summary>
    public static readonly DependencyProperty HighlightCurrentLineProperty = DependencyProperty.Register(
        nameof(HighlightCurrentLine),
        typeof(bool),
        typeof(CodeEditor),
        new PropertyMetadata(true, OnHighlightCurrentLineChanged));

    /// <summary>把空格与制表符显示成可见符号。</summary>
    public static readonly DependencyProperty ShowWhitespaceProperty = DependencyProperty.Register(
        nameof(ShowWhitespace),
        typeof(bool),
        typeof(CodeEditor),
        new PropertyMetadata(false, OnShowWhitespaceChanged));

    /// <summary>在每级缩进处画竖线。</summary>
    public static readonly DependencyProperty IndentGuidesProperty = DependencyProperty.Register(
        nameof(IndentGuides),
        typeof(bool),
        typeof(CodeEditor),
        new PropertyMetadata(false, OnIndentGuidesChanged));

    /// <summary>输入开括号时自动补闭括号。</summary>
    public static readonly DependencyProperty AutoCloseBracketsProperty = DependencyProperty.Register(
        nameof(AutoCloseBrackets),
        typeof(bool),
        typeof(CodeEditor),
        new PropertyMetadata(true));

    public static readonly DependencyProperty DocumentProperty = DependencyProperty.Register(
        nameof(Document),
        typeof(QueryDocument),
        typeof(CodeEditor),
        new PropertyMetadata(null, OnDocumentPropertyChanged));

    /// <summary>
    /// 语义分析用的编译选项：头部引用、NuGet 还原结果、所选 .NET 版本。
    /// </summary>
    /// <remarks>
    /// 少了它，编辑器会按「空上下文」报诊断：能跑的脚本一片 CS0246，或按宿主运行时误报。
    /// 由页签下发（见 <c>QueryTabViewModel.SemanticOptions</c>），编辑器不自己拼引用。
    /// </remarks>
    public static readonly DependencyProperty SnapshotOptionsProperty = DependencyProperty.Register(
        nameof(SnapshotOptions),
        typeof(CompileOptions),
        typeof(CodeEditor),
        new PropertyMetadata(null, OnSnapshotOptionsChanged));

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

    /// <summary>被「禁用全部断点」挂起的行号：边栏画成灰色空心圈，点击可删除。</summary>
    public static readonly DependencyProperty DisabledBreakpointsProperty = DependencyProperty.Register(
        nameof(DisabledBreakpoints),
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

    /// <summary>内联补全端口；为空时编辑器不响应补全快捷键（未接入 AI 的宿主）。</summary>
    public static readonly DependencyProperty AiCompletionProperty = DependencyProperty.Register(
        nameof(AiCompletion),
        typeof(IAiInlineCompletion),
        typeof(CodeEditor),
        new PropertyMetadata(null));

    public static KeyGesture CompletionGesture { get; } = new(Key.Space, ModifierKeys.Control);

    /// <summary>显式请求 AI 内联补全：Ctrl+Space 已被语义补全占用，这里再加 Alt 区分。</summary>
    public static KeyGesture InlineCompletionGesture { get; } = new(Key.Space, ModifierKeys.Control | ModifierKeys.Alt);

    public static KeyGesture FormatGesture { get; } = new(Key.F, ModifierKeys.Control | ModifierKeys.Shift);

    public static KeyGesture RenameGesture { get; } = new(Key.F2);

}
