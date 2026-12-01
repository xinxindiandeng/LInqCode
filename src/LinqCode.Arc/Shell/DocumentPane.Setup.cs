using System.Collections.Specialized;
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
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_document is not null)
        {
            _document.PropertyChanged -= OnDocumentPropertyChanged;
            _document.Breakpoints.CollectionChanged -= OnBreakpointsChanged;
            _document.DisabledBreakpoints.CollectionChanged -= OnBreakpointsChanged;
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
            _document.DisabledBreakpoints.CollectionChanged += OnBreakpointsChanged;
            _document.VerifiedBreakpoints.CollectionChanged += OnBreakpointsChanged;
            SyncTextFromDocument();
        }

        _semantics?.SetDocument(_document);
        UpdateBreakpointMargin();
        ApplyIndentOptions();
        ApplyEditorOptions();

        // 换文档后偏移对不上旧文本，多光标必须清掉。
        _multi.Clear();
        RefreshMultiHighlights();
        _executionRenderer?.SetLine(_document?.ExecutionLine ?? 0);
        ApplyResultsVisibility();
    }

    private void ConfigureEditor()    {
        // 缩进先给默认值，真正的配置在 OnDataContextChanged 拿到 Settings 后再灌一次：
        // 构造函数阶段 DataContext 还没设，这里读不到用户的设置。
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

        // 书签放在断点右边，两个边栏都能点，视觉上也不重叠。
        _bookmarkMargin.LineClicked += OnBookmarkLineClicked;
        EditorBox.TextArea.LeftMargins.Insert(1, _bookmarkMargin);
        EditorBox.TextArea.KeyDown += OnEditorKeyDown;
        // AI 补全的 Tab/Esc 必须在编辑器自己消费按键之前拦下，所以走隧道阶段。
        EditorBox.AddHandler(InputElement.KeyDownEvent, OnEditorTunnelKeyDown, RoutingStrategies.Tunnel);
        EditorBox.PointerWheelChanged += (_, _) => HideAiCompletion();
        EditorBox.TextArea.PointerPressed += OnEditorPointerPressed;
        _executionRenderer = new ExecutionLineRenderer(EditorBox.TextArea.TextView);
        EditorBox.TextArea.TextView.BackgroundRenderers.Add(_executionRenderer);
        _searchRenderer = new SearchMatchRenderer(EditorBox.TextArea.TextView);
        EditorBox.TextArea.TextView.BackgroundRenderers.Add(_searchRenderer);
        _indentGuideRenderer = new IndentGuideRenderer(EditorBox);
        EditorBox.TextArea.TextView.BackgroundRenderers.Add(_indentGuideRenderer);

        // 多光标附加区间复用同一套色块渲染：视觉上与查找命中一致，语义不同。
        _multiRenderer = new SearchMatchRenderer(EditorBox.TextArea.TextView);
        EditorBox.TextArea.TextView.BackgroundRenderers.Add(_multiRenderer);
        EditorBox.TextArea.TextEntering += OnMultiTextEntering;

        // 花括号折叠：WPF 端同款行为，折叠边栏由 FoldingManager 自己挂到左侧边栏列表尾部。
        _foldingManager = FoldingManager.Install(EditorBox.TextArea);
        _foldingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _foldingTimer.Tick += (_, _) =>
        {
            _foldingTimer.Stop();
            UpdateFoldings();
        };
        UpdateFoldings();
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
            _document?.VerifiedBreakpoints,
            _document?.DisabledBreakpoints);

}
