using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Lp.Abstractions.Results;
using Lp.UI.Debugging;
using Lp.UI.Localization;
using Lp.UI.Shell;
using Lp.UI.Themes;
using Microsoft.Web.WebView2.Core;

namespace Lp.UI.Results;

public partial class ResultsView : UserControl
{
    // WebView2 对 NavigateToString 的硬限制是 2 MB；留出余量后改用虚拟主机加载落盘页面。
    private const int NavigateToStringLimit = 1_500_000;
    private const int FallbackTextLimit = 500_000;
    private const string ResultsHostName = "lp-results.local";
    private static readonly TimeSpan LargeRenderInterval = TimeSpan.FromMilliseconds(750);

    private static readonly string ResultsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Lp",
        "Results");

    public static readonly DependencyProperty ChunksProperty = DependencyProperty.Register(
        nameof(Chunks),
        typeof(IEnumerable),
        typeof(ResultsView),
        new PropertyMetadata(null, OnChunksChanged));

    public static readonly DependencyProperty IsRunningProperty = DependencyProperty.Register(
        nameof(IsRunning),
        typeof(bool),
        typeof(ResultsView),
        new PropertyMetadata(false, OnStateChanged));

    public static readonly DependencyProperty AiServicesProperty = DependencyProperty.Register(
        nameof(AiServices),
        typeof(AiPanelServices),
        typeof(ResultsView),
        new PropertyMetadata(null, OnAiServicesChanged));

    private readonly DispatcherTimer _renderTimer;
    private bool _webViewReady;
    private bool _webViewInitializing;
    private bool _webViewFailed;
    private bool _resultsHostMapped;
    private bool _collapsed;
    private string? _currentHtmlFile;
    private long _lastHtmlBytes;
    private DateTime _lastLargeRender;
    private bool _renderPending;
    private string _activeTab = "results";
    private QueryTabViewModel? _viewModel;
    private CancellationTokenSource? _inspectionCts;
    private ResultSetItem[] _resultSets = [];

    // 各页签控件按需创建：没用到的页签不占启动时间和内存。
    private SyntaxTextView? _expressionView;
    private SqlTextView? _sqlView;
    private InspectionPanel? _inspectionPanel;
    private SyntaxTreeTableView? _syntaxTable;
    private DebugPanel? _debugPanel;
    private AiChatPanel? _aiPanel;
    private string _expressionText = string.Empty;
    private string _sqlText = string.Empty;

    public ResultsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;

        // 结果块是流式到达的：合并成每 ~60ms 一次刷新，避免逐块重建整页 HTML（O(n²)）。
        _renderTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(60),
        };
        _renderTimer.Tick += OnRenderTimerTick;
    }

    /// <summary>Syntax 页签选中的源码区间，冒泡给宿主窗口，由编辑器画高亮。</summary>
    public event EventHandler<SyntaxSpanSelection>? SyntaxSpanSelected;

    /// <summary>AI 页签的快捷问题（空串表示只打开助手），由宿主窗口转给 MainViewModel。</summary>
    public event EventHandler<string>? AiPromptRequested;

    private void OnSyntaxSpanSelected(object? sender, SyntaxSpanSelection e) => SyntaxSpanSelected?.Invoke(this, e);

    /// <summary>打开 AI 页签并把问题交给内嵌对话；没有面板时退回完整助手。</summary>
    public void AskAi(string? prompt)
    {
        EnsureTabContent("ai");
        if (AiTab.IsChecked != true)
        {
            AiTab.IsChecked = true;
        }

        ShowTab("ai");
        _aiPanel?.Ask(prompt);
    }

    private void OnOpenAssistantRequested(object? sender, EventArgs e) =>
        AiPromptRequested?.Invoke(this, string.Empty);

    private static void OnAiServicesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (((ResultsView)d)._aiPanel is { } panel)
        {
            panel.Services = e.NewValue as AiPanelServices;
        }
    }

    public IEnumerable? Chunks
    {
        get => (IEnumerable?)GetValue(ChunksProperty);
        set => SetValue(ChunksProperty, value);
    }

    public bool IsRunning
    {
        get => (bool)GetValue(IsRunningProperty);
        set => SetValue(IsRunningProperty, value);
    }

    /// <summary>AI 端口由窗口注入；结果区不认识 MainViewModel，也不直接引用 AI 实现。</summary>
    public AiPanelServices? AiServices
    {
        get => (AiPanelServices?)GetValue(AiServicesProperty);
        set => SetValue(AiServicesProperty, value);
    }

    private static void OnChunksChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (ResultsView)d;
        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= view.OnCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection)
        {
            newCollection.CollectionChanged += view.OnCollectionChanged;
        }

        view.Rebuild();
    }

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ResultsView)d).Rebuild();

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRebuild();

    private void ScheduleRebuild()
    {
        if (_renderPending)
        {
            return;
        }

        _renderPending = true;
        _renderTimer.Start();
    }

    private void OnRenderTimerTick(object? sender, EventArgs e)
    {
        _renderTimer.Stop();
        _renderTimer.Interval = TimeSpan.FromMilliseconds(60);
        _renderPending = false;
        if (IsLoaded)
        {
            Rebuild();
        }
    }

    private void ScheduleRebuildAfter(TimeSpan delay)
    {
        if (_renderPending)
        {
            return;
        }

        _renderPending = true;
        _renderTimer.Interval = delay < TimeSpan.FromMilliseconds(60) ? TimeSpan.FromMilliseconds(60) : delay;
        _renderTimer.Start();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as QueryTabViewModel;
        if (_viewModel is not null && IsLoaded)
        {
            // 未加载时不订阅：页签卸载后视图可能先于 DataContext 释放，
            // 订阅会让 ViewModel 反向持有视图；Loaded 时会补上。
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        RefreshAuxiliaryTexts();
        MaybeLoadInspection();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(QueryTabViewModel.ExpressionTreeText):
            case nameof(QueryTabViewModel.SqlText):
                RefreshAuxiliaryTexts();
                break;
            case nameof(QueryTabViewModel.Inspection):
            case nameof(QueryTabViewModel.NativeInspection):
                MaybeLoadInspection();
                break;
            case nameof(QueryTabViewModel.IsDebugging):
                if (_viewModel?.IsDebugging == true)
                {
                    if (_activeTab != "debug")
                    {
                        DebugTab.IsChecked = true;
                    }
                }
                else if (_viewModel is { DebugSessionRan: false } && _activeTab == "debug")
                {
                    // 会话根本没启动成功（编译/适配器错误），回到结果页展示错误而不是留一个空白调试页。
                    ResultsTab.IsChecked = true;
                }

                break;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 订阅/退订成对放在 Loaded/Unloaded：页签卸载后重新加载仍能跟随主题。
        ThemeManager.ThemeChanged -= OnThemeChanged;
        ThemeManager.ThemeChanged += OnThemeChanged;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        Rebuild();
    }

    /// <summary>WebView2 只在真正需要展示结果时才初始化，避免每次启动都付这笔开销。</summary>
    private async Task EnsureWebViewAsync()
    {
        if (_webViewReady || _webViewInitializing || _webViewFailed)
        {
            return;
        }

        _webViewInitializing = true;
        try
        {
            // 用户数据目录必须离开程序目录，避免 WebView2 在安装/便携目录写入数百 MB 缓存。
            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Lp",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);
            var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder)
                .ConfigureAwait(true);
            await WebView.EnsureCoreWebView2Async(environment).ConfigureAwait(true);
            WebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            TryMapResultsFolder();
            ApplyWebViewBackground();
            _webViewReady = true;
        }
        catch (Exception)
        {
            // 没有 WebView2 Runtime 时降级为纯文本，且不再重试。
            _webViewFailed = true;
        }
        finally
        {
            _webViewInitializing = false;
        }

        Rebuild();
    }

    /// <summary>只创建当前页签的控件；没点过的页签保持空宿主。</summary>
    private void EnsureTabContent(string tag)
    {
        switch (tag)
        {
            case "expression":
                if (_expressionView is null)
                {
                    _expressionView = new SyntaxTextView { Text = _expressionText };
                    ExpressionContent.Content = _expressionView;
                }

                break;
            case "sql":
                if (_sqlView is null)
                {
                    _sqlView = new SqlTextView { Text = _sqlText };
                    SqlContent.Content = _sqlView;
                }

                break;
            case "inspection":
                if (_inspectionPanel is null)
                {
                    _inspectionPanel = new InspectionPanel();
                    _inspectionPanel.SetBinding(
                        InspectionPanel.InspectionProperty,
                        new Binding(nameof(QueryTabViewModel.Inspection)));
                    _inspectionPanel.SetBinding(
                        InspectionPanel.NativeInspectionProperty,
                        new Binding(nameof(QueryTabViewModel.NativeInspection)));
                    Inspection.Content = _inspectionPanel;
                }

                break;
            case "syntax":
                if (_syntaxTable is null)
                {
                    _syntaxTable = new SyntaxTreeTableView();
                    _syntaxTable.SetBinding(
                        SyntaxTreeTableView.SnapshotProperty,
                        new Binding(nameof(QueryTabViewModel.SyntaxTree)));
                    _syntaxTable.SpanSelected += OnSyntaxSpanSelected;
                    SyntaxTable.Content = _syntaxTable;
                }

                break;
            case "debug":
                if (_debugPanel is null)
                {
                    _debugPanel = new DebugPanel();
                    _debugPanel.SetBinding(DebugPanel.DebuggerProperty, new Binding("DataContext.Debugger")
                    {
                        RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Window), 1),
                    });
                    DebugHost.Content = _debugPanel;
                }

                break;
            case "ai":
                if (_aiPanel is null)
                {
                    _aiPanel = new AiChatPanel { Services = AiServices };
                    _aiPanel.OpenAssistantRequested += OnOpenAssistantRequested;
                    AiHost.Content = _aiPanel;
                }
                else
                {
                    _aiPanel.Services = AiServices;
                }

                break;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _renderTimer.Stop();
        _renderPending = false;
        ThemeManager.ThemeChanged -= OnThemeChanged;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _inspectionCts?.Cancel();
        _inspectionCts?.Dispose();
        _inspectionCts = null;
    }

    private async void OnThemeChanged(object? sender, EventArgs e)
    {
        ApplyWebViewBackground();
        if (!_webViewReady || WebView.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            // 颜色全在 CSS 变量里：只翻一个 data-theme 属性，不重建文档、不重排已渲染的结果。
            var theme = ThemeManager.IsDark ? "dark" : "light";
            await WebView.CoreWebView2
                .ExecuteScriptAsync($"document.documentElement.dataset.theme = '{theme}';")
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // 还没有完成导航时脚本会失败；重新导航会用当前主题生成新页面。
            Debug.WriteLine($"结果主题切换失败：{ex}");
            Rebuild();
        }
    }

    private void ApplyWebViewBackground()
    {
        var color = ThemeManager.IsDark
            ? System.Drawing.Color.FromArgb(0x1E, 0x1E, 0x1E)
            : System.Drawing.Color.FromArgb(0xFF, 0xFF, 0xFF);
        WebView.DefaultBackgroundColor = color;
    }

    private void TryMapResultsFolder()
    {
        try
        {
            Directory.CreateDirectory(ResultsFolder);
            WebView.CoreWebView2!.SetVirtualHostNameToFolderMapping(
                ResultsHostName,
                ResultsFolder,
                CoreWebView2HostResourceAccessKind.Allow);
            _resultsHostMapped = true;
            CleanupResultFiles(_currentHtmlFile ?? string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // 落盘目录不可用时仍可用 NavigateToString 展示小结果。
            _resultsHostMapped = false;
            Debug.WriteLine($"结果目录映射失败：{ex}");
        }
    }

    /// <summary>超过 WebView2 的 2 MB 限制时写到本地目录，通过虚拟主机导航。</summary>
    private void NavigateToHtml(string html, long byteCount)
    {
        var core = WebView.CoreWebView2;
        if (core is null)
        {
            return;
        }

        if (html.Length <= 1_000_000 && byteCount <= NavigateToStringLimit)
        {
            WebView.NavigateToString(html);
            return;
        }

        if (!_resultsHostMapped)
        {
            WebView.NavigateToString(BuildSizeLimitPage());
            return;
        }

        try
        {
            Directory.CreateDirectory(ResultsFolder);
            var path = Path.Combine(ResultsFolder, $"result-{Guid.NewGuid():N}.html");
            File.WriteAllText(path, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            _currentHtmlFile = path;
            core.Navigate($"https://{ResultsHostName}/{Path.GetFileName(path)}");
            CleanupResultFiles(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WebView.NavigateToString(BuildSizeLimitPage(ex.Message));
        }
    }

    private static void CleanupResultFiles(string keep)
    {
        try
        {
            if (!Directory.Exists(ResultsFolder))
            {
                return;
            }

            var cutoff = DateTime.UtcNow.AddDays(-1);
            var files = Directory.EnumerateFiles(ResultsFolder, "result-*.html")
                .Select(path => new FileInfo(path))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ToArray();
            for (var i = 0; i < files.Length; i++)
            {
                var file = files[i];
                if (string.Equals(file.FullName, keep, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (i >= 10 || file.LastWriteTimeUtc < cutoff)
                {
                    try
                    {
                        file.Delete();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // 浏览器仍占用时留到下次清理。
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"清理结果文件失败：{ex}");
        }
    }

    private static string BuildSizeLimitPage(string? detail = null)
    {
        var theme = ThemeManager.IsDark ? "dark" : "light";
        var message = string.IsNullOrEmpty(detail)
            ? "输出超过 WebView 单页上限，已停止渲染。请减少 Dump 内容后重试。"
            : "输出超过 WebView 单页上限，且无法写入结果目录：" + detail;
        return $$"""
            <!DOCTYPE html><html data-theme="{{theme}}"><head><meta charset="utf-8" />
            <style>body{margin:0;padding:24px;font:13px "Segoe UI","Microsoft YaHei UI",sans-serif;
              background:{{(theme == "dark" ? "#1e1e1e" : "#fff")}};color:{{(theme == "dark" ? "#d4d4d4" : "#1f1f1f")}};}</style>
            </head><body>{{WebUtility.HtmlEncode(message)}}</body></html>
            """;
    }

    /// <summary>供工具栏“结果/表格”按钮调用：展开结果区并切回结果页签。</summary>
    public void ShowResults()
    {
        if (!IsInitialized)
        {
            return;
        }

        _collapsed = false;
        ResultsTab.IsChecked = true;
        ShowTab("results");
    }

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || sender is not FrameworkElement { Tag: string tag })
        {
            return;
        }

        ShowTab(tag);
    }

    private void ShowTab(string tag)
    {
        // 先按需实例化当前页签的内容，再切可见性，避免空页签闪一下。
        EnsureTabContent(tag);
        _activeTab = tag;
        Body.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        ResultsHost.Visibility = tag == "results" ? Visibility.Visible : Visibility.Collapsed;
        ExpressionHost.Visibility = tag == "expression" ? Visibility.Visible : Visibility.Collapsed;
        SqlHost.Visibility = tag == "sql" ? Visibility.Visible : Visibility.Collapsed;
        Inspection.Visibility = tag == "inspection" ? Visibility.Visible : Visibility.Collapsed;
        SyntaxTable.Visibility = tag == "syntax" ? Visibility.Visible : Visibility.Collapsed;
        DebugHost.Visibility = tag == "debug" ? Visibility.Visible : Visibility.Collapsed;
        AiHost.Visibility = tag == "ai" ? Visibility.Visible : Visibility.Collapsed;
        InspectionTools.Visibility = tag == "inspection" ? Visibility.Visible : Visibility.Collapsed;

        if (tag != "syntax")
        {
            // 离开 Syntax 页签就把编辑器里的高亮收掉，免得留下一个没有出处的色块。
            SyntaxSpanSelected?.Invoke(this, SyntaxSpanSelection.None);
        }

        if (tag == "results")
        {
            Rebuild();
        }

        if (tag is "expression" or "syntax")
        {
            _ = EnsureSyntaxThenRefreshAsync();
        }

        RefreshAuxiliaryTexts();
        if (tag == "inspection")
        {
            ApplyPaneToggles();
            MaybeLoadInspection();
        }
    }

    private async Task EnsureSyntaxThenRefreshAsync()
    {
        var tab = _viewModel;
        if (tab is null)
        {
            return;
        }

        await tab.EnsureSyntaxAsync().ConfigureAwait(true);
        RefreshAuxiliaryTexts();
    }

    private void RefreshAuxiliaryTexts()
    {
        _expressionText = _viewModel?.ExpressionTreeText ?? string.Empty;
        if (_expressionView is not null)
        {
            _expressionView.Text = _expressionText;
        }

        ExpressionEmpty.Visibility = string.IsNullOrWhiteSpace(_expressionText)
            ? Visibility.Visible
            : Visibility.Collapsed;

        _sqlText = _viewModel?.SqlText ?? string.Empty;
        if (_sqlView is not null)
        {
            _sqlView.Text = _sqlText;
        }

        SqlEmpty.Visibility = string.IsNullOrWhiteSpace(_sqlText)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void MaybeLoadInspection()
    {
        if (_activeTab != "inspection" || _viewModel is null)
        {
            return;
        }

        _inspectionCts ??= new CancellationTokenSource();
        var token = _inspectionCts.Token;
        try
        {
            await _viewModel.EnsureInspectionAsync(token).ConfigureAwait(true);
            await _viewModel.EnsureNativeInspectionAsync(token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // 视图已卸载
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"IL 检查失败：{ex}");
        }
    }

    private void OnPaneToggleChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            ApplyPaneToggles();
        }
    }

    private void ApplyPaneToggles() =>
        _inspectionPanel?.SetPanes(ShowCSharpCheck.IsChecked == true, ShowNativeCheck.IsChecked == true);

    private void OnCollapseClick(object sender, RoutedEventArgs e)
    {
        _collapsed = !_collapsed;
        Body.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        if (!_collapsed && _activeTab == "results")
        {
            // 折叠期间可能攒了未渲染的结果，展开时补一次。
            Rebuild();
        }
    }

    private void Rebuild()
    {
        // 绑定源是 ObservableCollection；直接按只读列表遍历，避免每次刷新都整体拷贝。
        var chunks = Chunks as IReadOnlyList<ResultChunk>
            ?? Chunks?.Cast<ResultChunk>().ToArray()
            ?? Array.Empty<ResultChunk>();

        // 结果页真正有输出时才初始化 WebView2；空启动不再付这份开销。
        if (IsLoaded && _activeTab == "results" && !_webViewReady && (chunks.Count > 0 || IsRunning))
        {
            _ = EnsureWebViewAsync();
        }

        StatusText.Text = IsRunning
            ? LocalizationHub.Current?["Results.Running"] ?? "Running..."
            : string.Empty;
        RunningBadge.Visibility = string.IsNullOrEmpty(StatusText.Text)
            ? Visibility.Collapsed
            : Visibility.Visible;

        var gridCount = 0;
        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            if (chunk.Kind == ResultPayloadKind.Grid && chunk.Grid is not null)
            {
                gridCount++;
            }
        }

        var showGrid = gridCount > 0 && gridCount == chunks.Count;

        GridHost.Visibility = showGrid ? Visibility.Visible : Visibility.Collapsed;
        WebView.Visibility = showGrid || !_webViewReady ? Visibility.Collapsed : Visibility.Visible;
        FallbackBox.Visibility = showGrid || _webViewReady ? Visibility.Collapsed : Visibility.Visible;

        EmptyText.Visibility = chunks.Count == 0 && !IsRunning && !_webViewReady && !showGrid
            ? Visibility.Visible
            : Visibility.Collapsed;

        FallbackBox.Text = _webViewReady ? string.Empty : BuildFallbackText(chunks);

        if (showGrid)
        {
            UpdateResultSets(chunks);
            return;
        }

        GridResults.Source = null;
        if (!_webViewReady || _activeTab != "results" || _collapsed)
        {
            // 不可见时不导航；切回结果页或展开时会再 Rebuild 一次。
            return;
        }

        if (IsRunning && _lastHtmlBytes > NavigateToStringLimit)
        {
            var elapsed = DateTime.UtcNow - _lastLargeRender;
            if (elapsed < LargeRenderInterval)
            {
                // 大结果每 750ms 最多重建/落盘一次；运行结束后由状态变化触发最终渲染。
                ScheduleRebuildAfter(LargeRenderInterval - elapsed);
                return;
            }
        }

        var html = BuildHtml(chunks);
        _lastHtmlBytes = Encoding.UTF8.GetByteCount(html);
        if (_lastHtmlBytes > NavigateToStringLimit)
        {
            _lastLargeRender = DateTime.UtcNow;
        }

        NavigateToHtml(html, _lastHtmlBytes);
    }

    private static string BuildFallbackText(IReadOnlyList<ResultChunk> chunks)
    {
        var builder = new StringBuilder();
        foreach (var chunk in chunks)
        {
            var line = chunk.Text ?? chunk.Error?.Message ?? string.Empty;
            var remaining = FallbackTextLimit - builder.Length;
            if (remaining <= 0)
            {
                builder.AppendLine("[输出过多，已截断]");
                break;
            }

            if (line.Length > remaining)
            {
                builder.Append(line.AsSpan(0, remaining)).AppendLine("…");
                break;
            }

            builder.AppendLine(line);
        }

        return builder.ToString();
    }

    private void UpdateResultSets(IReadOnlyList<ResultChunk> gridChunks)
    {
        var selected = ResultSetPicker.SelectedIndex;
        var items = gridChunks
            .Select((chunk, index) => new ResultSetItem(
                string.IsNullOrEmpty(chunk.Title)
                    ? (LocalizationHub.Current?.Format("Grid.ResultSet", index + 1) ?? $"Result {index + 1}")
                    : chunk.Title,
                ToRows(chunk.Grid!)))
            .ToArray();

        _resultSets = items;
        ResultSetPicker.ItemsSource = items;
        ResultSetPicker.DisplayMemberPath = nameof(ResultSetItem.Title);
        ResultSetPicker.SelectedIndex = selected >= 0 && selected < items.Length ? selected : 0;
        if (items.Length <= 1)
        {
            GridResults.Source = items[0].Rows;
        }
    }

    private void OnResultSetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ResultSetPicker.SelectedItem is ResultSetItem item)
        {
            GridResults.Source = item.Rows;
        }
    }

    private static IReadOnlyList<IDictionary<string, string?>> ToRows(GridPayload grid)
    {
        var names = new List<string>(grid.Columns.Count);
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in grid.Columns)
        {
            var name = string.IsNullOrEmpty(column) ? "Column" : column;
            if (used.TryGetValue(name, out var count))
            {
                used[name] = count + 1;
                name = $"{name} ({count + 1})";
            }
            else
            {
                used[name] = 1;
            }

            names.Add(name);
        }

        var rows = new List<IDictionary<string, string?>>(grid.Rows.Count);
        foreach (var values in grid.Rows)
        {
            var row = new Dictionary<string, string?>(names.Count, StringComparer.Ordinal);
            for (var index = 0; index < names.Count; index++)
            {
                row[names[index]] = index < values.Count ? values[index] : null;
            }

            rows.Add(row);
        }

        return rows;
    }

    private sealed record ResultSetItem(string Title, IReadOnlyList<IDictionary<string, string?>> Rows);

    /// <summary>混合输出里 Grid 块不能走独立 GridHost，否则会退化成空文本而从结果页消失。</summary>
    private static void AppendGridHtml(StringBuilder builder, ResultChunk chunk)
    {
        var grid = chunk.Grid!;
        if (!string.IsNullOrEmpty(chunk.Title))
        {
            builder.Append("<div class=\"lp-title\">")
                .Append(WebUtility.HtmlEncode(chunk.Title))
                .Append("</div>");
        }

        builder.Append("<table class=\"lp-table\"><thead><tr>");
        foreach (var column in grid.Columns)
        {
            builder.Append("<th>").Append(WebUtility.HtmlEncode(column)).Append("</th>");
        }

        builder.Append("</tr></thead><tbody>");
        foreach (var row in grid.Rows)
        {
            builder.Append("<tr>");
            for (var index = 0; index < grid.Columns.Count; index++)
            {
                builder.Append("<td>")
                    .Append(WebUtility.HtmlEncode(index < row.Count ? row[index] : null))
                    .Append("</td>");
            }

            builder.Append("</tr>");
        }

        builder.Append("</tbody></table>");
    }

    private string BuildHtml(IReadOnlyList<ResultChunk> chunks)
    {
        var theme = ThemeManager.IsDark ? "dark" : "light";

        var builder = new StringBuilder(4096);
        builder.Append($$"""
            <!DOCTYPE html><html data-theme="{{theme}}"><head><meta charset="utf-8" />
            <style>
            :root{color-scheme:light;--lp-bg:#ffffff;--lp-fg:#1f1f1f;--lp-border:#e3e3e3;
              --lp-header:#f3f3f3;--lp-alt:#f7f7f7;--lp-key:#0b6dbd;--lp-string:#a31515;
              --lp-number:#098658;--lp-muted:#6e6e6e;--lp-note:#af00db;--lp-console:#1f1f1f;
              --lp-error-bg:#fde7e9;--lp-error:#c42b1c;}
            :root[data-theme="dark"]{color-scheme:dark;--lp-bg:#1e1e1e;--lp-fg:#d4d4d4;
              --lp-border:#3f3f46;--lp-header:#2d2d30;--lp-alt:#252526;--lp-key:#4ec9b0;
              --lp-string:#ce9178;--lp-number:#b5cea8;--lp-muted:#808080;--lp-note:#c586c0;
              --lp-console:#cccccc;--lp-error-bg:#442726;--lp-error:#f14c4c;}
            html,body{margin:0;padding:0;background:var(--lp-bg);color:var(--lp-fg);
              font-family:"Segoe UI","Microsoft YaHei UI",sans-serif;font-size:13px;}
            .lp-results{padding:12px 16px;}
            .lp-dump{margin:0 0 14px 0;}
            .lp-title{font-weight:600;color:var(--lp-key);margin:4px 0 6px 0;}
            table.lp-table{border-collapse:collapse;margin:2px 0 8px 0;min-width:180px;}
            table.lp-table th{background:var(--lp-header);text-align:left;font-weight:600;
              border:1px solid var(--lp-border);padding:4px 10px;}
            table.lp-table td{border:1px solid var(--lp-border);padding:3px 10px;vertical-align:top;}
            table.lp-table tr:nth-child(even) td{background:var(--lp-alt);}
            .lp-key{color:var(--lp-key);padding-right:8px;white-space:nowrap;}
            .lp-string{color:var(--lp-string);} .lp-number{color:var(--lp-number);}
            .lp-null{color:var(--lp-muted);font-style:italic;}
            .lp-type{color:var(--lp-muted);font-size:11px;} .lp-note{color:var(--lp-note);font-size:11px;}
            .lp-exception{background:var(--lp-error-bg);border-left:3px solid var(--lp-error);padding:8px 12px;margin:0 0 12px 0;}
            .lp-exception .lp-ex-type{color:var(--lp-error);font-weight:600;}
            .lp-exception pre{white-space:pre-wrap;margin:6px 0 0 0;font-family:Consolas,monospace;font-size:12px;}
            pre.lp-console{white-space:pre-wrap;margin:0 0 8px 0;color:var(--lp-console);font-family:Consolas,monospace;font-size:12px;}
            .lp-empty{color:var(--lp-muted);text-align:center;margin-top:28px;}
            </style></head><body><div class="lp-results">
            """);

        if (chunks.Count == 0)
        {
            // 首次运行编译/启动宿主期间先给一句"正在运行"，避免面板看起来毫无反应。
            var placeholder = IsRunning ? "Results.Running" : "Results.Empty";
            builder.Append("<div class=\"lp-empty\">")
                .Append(WebUtility.HtmlEncode(LocalizationHub.Current?[placeholder] ?? string.Empty))
                .Append("</div>");
        }

        foreach (var chunk in chunks)
        {
            switch (chunk.Kind)
            {
                case ResultPayloadKind.Html:
                    builder.Append(chunk.Html);
                    break;
                case ResultPayloadKind.Text:
                    builder.Append("<pre class=\"lp-console\">")
                        .Append(WebUtility.HtmlEncode(chunk.Text ?? string.Empty))
                        .Append("</pre>");
                    break;
                case ResultPayloadKind.Grid when chunk.Grid is not null:
                    AppendGridHtml(builder, chunk);
                    break;
                case ResultPayloadKind.Error:
                    builder.Append("<div class=\"lp-exception\"><div class=\"lp-ex-type\">")
                        .Append(WebUtility.HtmlEncode(chunk.Error?.ExceptionType ?? "Error"))
                        .Append("</div><div>")
                        .Append(WebUtility.HtmlEncode(chunk.Error?.Message ?? chunk.Text ?? string.Empty))
                        .Append("</div>");
                    var reportId = chunk.Error?.ReportId;
                    if (!string.IsNullOrEmpty(reportId))
                    {
                        var localizer = LocalizationHub.Current;
                        var reportText = localizer?.Format("Results.ReportId", reportId)
                            ?? "Report ID: " + reportId;
                        builder.Append("<div class=\"lp-error-report\">")
                            .Append(WebUtility.HtmlEncode(reportText))
                            .Append("</div>");
                    }

                    if (!string.IsNullOrEmpty(chunk.Error?.Details))
                    {
                        builder.Append("<pre>").Append(WebUtility.HtmlEncode(chunk.Error.Details)).Append("</pre>");
                    }

                    builder.Append("</div>");
                    break;
                default:
                    builder.Append("<pre class=\"lp-console\">")
                        .Append(WebUtility.HtmlEncode(chunk.Text ?? string.Empty))
                        .Append("</pre>");
                    break;
            }
        }

        builder.Append("</div></body></html>");
        return builder.ToString();
    }
}
