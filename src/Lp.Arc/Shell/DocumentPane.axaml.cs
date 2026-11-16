using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Editing;
using Lp.Arc.Editor;
using Lp.Arc.Localization;
using Lp.Arc.Services.Documents;
using Lp.Localization;

namespace Lp.Arc.Shell;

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
    private ExecutionLineRenderer? _executionRenderer;
    private SemanticEditor? _semantics;

    /// <summary>隐藏结果面板前的行高：再次显示时回到用户拖出来的高度，而不是写死的 320。</summary>
    private GridLength _resultsHeight = new(320);

    /// <summary>编辑器总行数，转到行对话框用它校验输入。</summary>
    public int LineCount => EditorBox.Document.LineCount;

    /// <summary>当前光标行（1 基）：F9 切换断点、调试菜单都读它。</summary>
    public int CaretLine => EditorBox.TextArea.Caret.Line;
    public DocumentPane()
    {
        InitializeComponent();
        ConfigureEditor();
        _semantics = new SemanticEditor(EditorBox);

        EditorBox.TextChanged += OnEditorTextChanged;
        EditorBox.TextArea.Caret.PositionChanged += OnCaretPositionChanged;

        // 主题切换要在「变体已经生效」之后再取色：事件里直接读 ActualThemeVariant 拿到的是旧值。
        ActualThemeVariantChanged += (_, _) =>
            Dispatcher.UIThread.Post(ApplyHighlighting, DispatcherPriority.Background);

        ApplyHighlighting();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_document is not null)
        {
            _document.PropertyChanged -= OnDocumentPropertyChanged;
            _document.Breakpoints.CollectionChanged -= OnBreakpointsChanged;
            _document.VerifiedBreakpoints.CollectionChanged -= OnBreakpointsChanged;
        }

        if (_settings is not null)
        {
            _settings.PropertyChanged -= OnSettingsPropertyChanged;
        }

        _document = DataContext as ArcDocument;
        _settings = _document?.Settings;
        if (_settings is not null)
        {
            _settings.PropertyChanged += OnSettingsPropertyChanged;
        }

        if (_document is not null)
        {
            _document.PropertyChanged += OnDocumentPropertyChanged;
            _document.Breakpoints.CollectionChanged += OnBreakpointsChanged;
            _document.VerifiedBreakpoints.CollectionChanged += OnBreakpointsChanged;
            SyncTextFromDocument();
        }

        _semantics?.SetDocument(_document);
        UpdateBreakpointMargin();
        _executionRenderer?.SetLine(_document?.ExecutionLine ?? 0);
        ApplyResultsVisibility();
    }

    private void ConfigureEditor()    {
        EditorBox.Options.ConvertTabsToSpaces = true;
        EditorBox.Options.IndentationSize = 4;
        // 行号与代码之间留空隙：AvaloniaEdit 默认贴着文字，`1// 注释` 会看起来像一个词。
        var lineNumbers = EditorBox.TextArea.LeftMargins.OfType<LineNumberMargin>().FirstOrDefault();
        if (lineNumbers is not null)
        {
            lineNumbers.Margin = new Thickness(0, 0, 12, 0);
        }

        // 断点边栏放在行号左边；执行行是文字背后的底色，两者都跟着 TextView 的滚动重画。
        _breakpointMargin.LineClicked += OnBreakpointLineClicked;
        EditorBox.TextArea.LeftMargins.Insert(0, _breakpointMargin);
        _executionRenderer = new ExecutionLineRenderer(EditorBox.TextArea.TextView);
        EditorBox.TextArea.TextView.BackgroundRenderers.Add(_executionRenderer);
    }

    private void OnBreakpointLineClicked(object? sender, int line) => _document?.ToggleBreakpoint(line);

    private async void OnDebugStartClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_document is { } document)
        {
            await document.StartDebugAsync();
        }
    }

    private void OnClearConnectionClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_document is { } document)
        {
            document.Connection = null;
        }
    }

    private async void OnManageConnectionsClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_document?.ConnectionService is not { } service)
        {
            return;
        }

        var owner = TopLevel.GetTopLevel(this) as Window;
        var schema = (owner?.DataContext as ShellViewModel)?.Schema;
        var dialog = new Dialogs.ConnectionsDialog(service, schema);
        if (owner is null)
        {
            dialog.Show();
            return;
        }

        await dialog.ShowDialog(owner);
    }

    private void OnBreakpointsChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateBreakpointMargin();

    private void UpdateBreakpointMargin() =>
        _breakpointMargin.SetBreakpoints(
            _document?.Breakpoints ?? Enumerable.Empty<int>(),
            _document?.VerifiedBreakpoints);

    // ------------------------------------------------------------------ 编辑动作
    // 菜单动作都转给当前这一个 TextEditor；Undo/Redo/Cut/Copy/Paste 用控件自带实现，
    // 这样撤销栈、剪贴板（Avalonia 的跨平台 Clipboard）和选区行为与键盘操作完全一致。

    public void Undo() => RunEditorAction(() => EditorBox.Undo());

    public void Redo() => RunEditorAction(() => EditorBox.Redo());

    public void Cut() => RunEditorAction(EditorBox.Cut);

    public void Copy() => RunEditorAction(EditorBox.Copy);

    public void Paste() => RunEditorAction(EditorBox.Paste);

    public void SelectAll() => RunEditorAction(EditorBox.SelectAll);

    /// <summary>复制当前选中的整行（无选区时复制光标所在行），并把副本选中。</summary>
    public void DuplicateSelectedLines()
    {
        var document = EditorBox.Document;
        var (first, last) = SelectedLineRange();
        var start = document.GetLineByNumber(first).Offset;
        var end = document.GetLineByNumber(last).EndOffset;
        var block = document.GetText(start, end - start);
        var newline = DetectNewLine();

        using (document.RunUpdate())
        {
            document.Insert(end, newline + block);
        }

        EditorBox.Select(end + newline.Length, block.Length);
        EditorBox.Focus();
    }

    /// <summary>把选中的整行上移（-1）或下移（+1）；已经在顶/底时不动。</summary>
    public void MoveSelectedLines(int direction)
    {
        var document = EditorBox.Document;
        var (first, last) = SelectedLineRange();
        var blockStart = document.GetLineByNumber(first).Offset;
        var blockEnd = document.GetLineByNumber(last).EndOffset;
        var block = document.GetText(blockStart, blockEnd - blockStart);
        var newline = DetectNewLine();

        if (direction < 0)
        {
            if (first <= 1)
            {
                return;
            }

            var previous = document.GetLineByNumber(first - 1);
            var previousText = document.GetText(previous.Offset, previous.Length);
            using (document.RunUpdate())
            {
                document.Replace(previous.Offset, blockEnd - previous.Offset, block + newline + previousText);
            }

            EditorBox.Select(previous.Offset, block.Length);
        }
        else
        {
            if (last >= document.LineCount)
            {
                return;
            }

            var next = document.GetLineByNumber(last + 1);
            var nextText = document.GetText(next.Offset, next.Length);
            using (document.RunUpdate())
            {
                document.Replace(blockStart, next.EndOffset - blockStart, nextText + newline + block);
            }

            EditorBox.Select(blockStart + nextText.Length + newline.Length, block.Length);
        }

        EditorBox.Focus();
    }

    /// <summary>整行注释开关：全部已注释就取消，否则补上 <c>// </c>。</summary>
    public void ToggleComment() => ApplyComment(force: null);

    public void CommentLines() => ApplyComment(force: true);

    public void UncommentLines() => ApplyComment(force: false);

    private void ApplyComment(bool? force)
    {
        var document = EditorBox.Document;
        var (first, last) = SelectedLineRange();
        var lines = new List<AvaloniaEdit.Document.DocumentLine>(last - first + 1);
        for (var number = first; number <= last; number++)
        {
            lines.Add(document.GetLineByNumber(number));
        }

        var allCommented = lines
            .Where(line => line.Length > 0)
            .All(line => document.GetText(line.Offset, line.Length).TrimStart().StartsWith("//", StringComparison.Ordinal));
        var comment = force ?? !allCommented;

        using (document.RunUpdate())
        {
            // 从后往前改：插入/删除不会让前面还没处理的行偏移失效。
            for (var index = lines.Count - 1; index >= 0; index--)
            {
                var line = lines[index];
                if (line.Length == 0)
                {
                    continue;
                }

                var content = document.GetText(line.Offset, line.Length);
                var indent = content.Length - content.TrimStart().Length;
                var commented = content.TrimStart().StartsWith("//", StringComparison.Ordinal);

                if (comment && !commented)
                {
                    document.Insert(line.Offset + indent, "// ");
                }
                else if (!comment && commented)
                {
                    var remove = indent + 2 < content.Length && content[indent + 2] == ' ' ? 3 : 2;
                    document.Remove(line.Offset + indent, remove);
                }
            }
        }

        EditorBox.Focus();
    }

    private (int First, int Last) SelectedLineRange()
    {
        var document = EditorBox.Document;
        var start = Math.Clamp(EditorBox.SelectionStart, 0, document.TextLength);
        var length = Math.Clamp(EditorBox.SelectionLength, 0, document.TextLength - start);
        var first = document.GetLineByOffset(start).LineNumber;
        var last = length == 0
            ? first
            : document.GetLineByOffset(Math.Max(start, start + length - 1)).LineNumber;
        return (first, last);
    }

    private string DetectNewLine()
    {
        var text = EditorBox.Text;
        var index = text.IndexOf('\n');
        return index > 0 && text[index - 1] == '\r' ? "\r\n" : "\n";
    }

    /// <summary>转到指定行（1 基）；越界时收回到文档范围内，不抛异常。</summary>
    public void GoToLine(int line)
    {
        var target = Math.Clamp(line, 1, Math.Max(1, LineCount));
        EditorBox.ScrollToLine(target);
        EditorBox.TextArea.Caret.Line = target;
        EditorBox.TextArea.Caret.Column = 1;
        EditorBox.Focus();
    }

    /// <summary>
    /// 从当前光标/选区向前或向后找下一处。找不到时绕回文档开头/结尾再找一次，
    /// 与常见编辑器的 F3 行为一致；选中并滚动到匹配行，返回是否命中。
    /// </summary>
    public bool Find(string text, bool forward)
    {
        if (string.IsNullOrEmpty(text) || EditorBox.Text.Length == 0)
        {
            return false;
        }

        var source = EditorBox.Text;
        var index = forward
            ? FindForward(source, text)
            : FindBackward(source, text);
        if (index < 0)
        {
            return false;
        }

        EditorBox.Select(index, text.Length);
        EditorBox.ScrollToLine(EditorBox.Document.GetLineByOffset(index).LineNumber);
        EditorBox.Focus();
        return true;
    }

    private int FindForward(string source, string text)
    {
        var start = Math.Clamp(EditorBox.SelectionStart + EditorBox.SelectionLength, 0, source.Length);
        var index = source.IndexOf(text, start, StringComparison.Ordinal);
        return index < 0 && start > 0
            ? source.IndexOf(text, 0, StringComparison.Ordinal)
            : index;
    }

    private int FindBackward(string source, string text)
    {
        var caret = Math.Clamp(EditorBox.SelectionStart, 0, source.Length);
        var maxStart = source.Length - text.Length;
        if (maxStart < 0)
        {
            return -1;
        }

        var start = Math.Clamp(caret - 1, 0, maxStart);
        var index = source.LastIndexOf(text, start, StringComparison.Ordinal);
        // 光标已在文档开头时，从 0 找到的「上一处」其实就是当前位置，应当绕到结尾。
        return (index < 0 || (index == 0 && caret == 0)) && caret < source.Length
            ? source.LastIndexOf(text, StringComparison.Ordinal)
            : index;
    }

    private void RunEditorAction(Action action)
    {
        action();
        EditorBox.Focus();
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (_syncingText || _document is null)
        {
            return;
        }

        _syncingText = true;
        try
        {
            _document.Code = EditorBox.Text;
        }
        finally
        {
            _syncingText = false;
        }

        _semantics?.OnTextChanged();
    }

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ArcDocument.Code) or null)
        {
            SyncTextFromDocument();
            // 外部改 Code（安装 NuGet 引用会重写头部）时，编辑器文本已悄悄换掉，
            // TextChanged 被回环保护吞掉，所以这里补一次语义刷新。
            _semantics?.OnTextChanged();
            return;
        }

        if (e.PropertyName == nameof(ArcDocument.ExecutionLine))
        {
            var line = _document?.ExecutionLine ?? 0;
            _executionRenderer?.SetLine(line);
            if (line > 0)
            {
                EditorBox.ScrollToLine(Math.Clamp(line, 1, Math.Max(1, LineCount)));
            }

            return;
        }

        if (e.PropertyName == nameof(ArcDocument.NavigationLine) && _document is { NavigationLine: > 0 } document)
        {
            GoToLine(document.NavigationLine);
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ArcShellSettings.IsResultsVisible) or null)
        {
            ApplyResultsVisibility();
        }
    }

    /// <summary>
    /// 结果面板显隐。行高用代码改，因为 GridLength 不是可绑定属性；
    /// 隐藏时把分隔条也收掉，否则会留下一条能拖但拖不出东西的横线。
    /// </summary>
    private void ApplyResultsVisibility()
    {
        var visible = _settings?.IsResultsVisible ?? true;
        if (!visible && RootGrid.RowDefinitions[3].Height.Value > 0)
        {
            _resultsHeight = RootGrid.RowDefinitions[3].Height;
        }

        ResultsSplitter.IsVisible = visible;
        OutputPanel.IsVisible = visible;
        RootGrid.RowDefinitions[2].Height = visible ? new GridLength(5) : new GridLength(0);
        RootGrid.RowDefinitions[3].Height = visible ? _resultsHeight : new GridLength(0);
    }

    private void SyncTextFromDocument()
    {
        if (_document is null || _syncingText || EditorBox.Text == _document.Code)
        {
            return;
        }

        _syncingText = true;
        try
        {
            EditorBox.Text = _document.Code;
        }
        finally
        {
            _syncingText = false;
        }
    }

    /// <summary>行列回填到文档的状态栏字段（纯展示状态，所以放在文档上也能被验收断言）。</summary>
    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        if (_document is null)
        {
            return;
        }

        var caret = EditorBox.TextArea.Caret;
        _document.CaretText = Loc?.Format("Editor.Caret", caret.Line, caret.Column)
            ?? $"行 {caret.Line}，列 {caret.Column}";
        _semantics?.OnCaretMoved();
    }

    // ------------------------------------------------------------------ 语义动作
    // 菜单与快捷键都转给这一个 SemanticEditor；失败提示由它自己弹，面板不感知。

    public void ShowCompletion() => _semantics?.ShowCompletion();

    public Task GoToDefinitionAsync() => _semantics?.GoToDefinitionAsync() ?? Task.CompletedTask;

    public Task ShowQuickInfoAsync() => _semantics?.ShowQuickInfoAsync() ?? Task.CompletedTask;

    public Task GoToRenameAsync() => _semantics?.RenameAsync() ?? Task.CompletedTask;

    public Task FormatDocumentAsync() => _semantics?.FormatAsync() ?? Task.CompletedTask;

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    /// <summary>
    /// 按当前主题重建着色方案。
    /// </summary>
    /// <remarks>
    /// 两件事都要做，缺一不可：
    /// 一是换 <c>SyntaxHighlighting</c>（xshd 里的色值是构造期写死的，主题一变就得重新注入）；
    /// 二是显式重设 <see cref="TextElement.Foreground"/> 并让 TextView 重画——
    /// 默认前景色只在初始化时读一次，深色主题下普通标识符会仍然是近黑色。
    /// </remarks>
    private void ApplyHighlighting()
    {
        var dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;

        EditorBox.SyntaxHighlighting = EditorHighlighting.Create(dark);
        // 前景色优先取主题令牌；令牌缺失时退回与调色板一致的内置色，避免深色主题下文字仍是近黑色。
        EditorBox.Foreground = Avalonia.Application.Current is { } app
            && app.TryFindResource("EditorForegroundBrush", ActualThemeVariant, out var value)
            && value is IBrush brush
                ? brush
                : new SolidColorBrush(Color.Parse(dark ? "#FFE6E6E6" : "#FF1F1F1F"));
        EditorBox.TextArea.TextView.Redraw();
    }
}
