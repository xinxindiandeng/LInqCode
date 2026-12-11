using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.UI.Debugging;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    /// <summary>
    /// 离屏门禁专用开关：跳过 WebView2，结果区只走 WPF 自绘的降级文本。
    /// </summary>
    /// <remarks>
    /// WebView2 的像素由浏览器进程合成，<c>RenderTargetBitmap</c> 截不到 —— 截图只会剩下白底，
    /// 三张「不同场景」的 PNG 会一模一样（审计里就是这么出现的假通过）。
    /// 门禁要的是「结果内容确实画进了控件」，那就让结果落进 WPF 能画、能截的兜底控件里。
    /// 正常运行时该变量不存在，行为不变。
    /// </remarks>
    private static readonly bool WebViewDisabled =
        Environment.GetEnvironmentVariable("LINQCODE_SHOT_NO_WEBVIEW") is "1";

    /// <summary>
    /// 安全地取 <c>WebView.CoreWebView2</c>：浏览器进程崩溃后，该属性会**抛异常**而不是返回 null。
    /// </summary>
    /// <remarks>
    /// 【为什么必须有这一层】结果区的重建挂在 <c>IsRunning</c> 这类属性的绑定回调上。
    /// 浏览器进程一崩，<c>CoreWebView2</c> 的 getter 直接抛 <see cref="InvalidOperationException"/>，
    /// 异常沿绑定回调冒回 ViewModel 的 setter，把 EndRun 里后面的语句全部跳过 ——
    /// 实测表现是「状态栏永久停在运行中、运行按钮再也不可用」，而且只在 WebView2 崩溃时发生，
    /// 平时完全看不出来。这里把「崩溃」降级成 <see langword="null"/>，
    /// 结果区退回纯文本（<c>FallbackBox</c>），界面其余部分照常工作。
    /// </remarks>
    private CoreWebView2? Core
    {
        get
        {
            try
            {
                return WebView.CoreWebView2;
            }
            catch (InvalidOperationException ex)
            {
                _webViewReady = false;
                _webViewFailed = true;
                Debug.WriteLine($"WebView2 浏览器进程不可用，降级为纯文本：{ex.Message}");
                return null;
            }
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

        // WebView2 可能在首次 Loaded 之前就已初始化：这里补挂，避免卸载后重载时事件断掉。
        AttachWebViewEvents(true);
        Rebuild();
    }

    /// <summary>
    /// WebView2 事件只在「视图已加载」期间挂着；卸载时撤掉，否则控件被释放后
    /// 仍持有本视图（结果区是页签级控件，反复开关会累积订阅）。
    /// </summary>
    private void AttachWebViewEvents(bool attach)
    {
        if (Core is null || _webViewEventsAttached == attach)
        {
            return;
        }

        _webViewEventsAttached = attach;
        if (attach)
        {
            Core.NavigationCompleted += OnWebViewNavigationCompleted;
            Core.WebMessageReceived += OnWebViewMessageReceived;
            Core.ProcessFailed += OnWebViewProcessFailed;
        }
        else
        {
            Core.NavigationCompleted -= OnWebViewNavigationCompleted;
            Core.WebMessageReceived -= OnWebViewMessageReceived;
            Core.ProcessFailed -= OnWebViewProcessFailed;
        }
    }

    /// <summary>
    /// 浏览器进程退出（崩溃 / 被杀 / 内存超限）：把结果区切到纯文本，并提示一次。
    /// </summary>
    /// <remarks>
    /// 不处理的话，之后的每次访问 <c>CoreWebView2</c> 都会抛「浏览器进程已崩溃」，
    /// 结果区永久停在最后一帧或空白，且没有重试路径。降级至少要让人看到结果。
    /// </remarks>
    private void OnWebViewProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (!_webViewReady)
        {
            return;
        }

        _webViewReady = false;
        _webViewFailed = true;
        Debug.WriteLine($"WebView2 进程失败：{e.ProcessFailedKind}（{e.Reason}）");
        Rebuild();
    }

    /// <summary>WebView2 只在真正需要展示结果时才初始化，避免每次启动都付这份开销。</summary>
    private async Task EnsureWebViewAsync()
    {
        if (_webViewReady || _webViewInitializing || _webViewFailed || WebViewDisabled)
        {
            return;
        }

        _webViewInitializing = true;
        try
        {
            // 用户数据目录必须离开程序目录，避免 WebView2 在安装/便携目录写入数百 MB 缓存。
            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LinqCode",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);
            var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder)
                .ConfigureAwait(true);
            await WebView.EnsureCoreWebView2Async(environment).ConfigureAwait(true);
            // 初始化刚完成时 Core 必然非空；这里用局部变量而不是连读三次属性，
            // 既避开可空警告，也避免中途崩溃时读到 null 后再抛一次。
            var core = Core ?? throw new InvalidOperationException("WebView2 初始化后仍取不到 CoreWebView2。");
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            TryMapResultsFolder();
            ApplyWebViewBackground();
            AttachWebViewEvents(true);
            _webViewReady = true;
        }
        catch (Exception ex)
        {
            // 没有 WebView2 Runtime 时降级为纯文本，且不再重试。
            Debug.WriteLine($"WebView2 初始化失败，降级为纯文本：{ex}");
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

        // 结果区是页签级控件：卸载时撤掉 WebView2 事件，避免控件释放后仍被事件持有。
        AttachWebViewEvents(false);
        _inspectionCts?.Cancel();
        _inspectionCts?.Dispose();
        _inspectionCts = null;
    }

    private async void OnThemeChanged(object? sender, EventArgs e)
    {
        ApplyWebViewBackground();
        if (!_webViewReady || Core is null)
        {
            return;
        }

        try
        {
            // 颜色全在 CSS 变量里：只翻一个 data-theme 属性，不重建文档、不重排已渲染的结果。
            var theme = ThemeManager.IsDark ? "dark" : "light";
            await Core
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
            Core!.SetVirtualHostNameToFolderMapping(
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

    /// <summary>导航完成后补一次「贴底」：刷新出来的是新文档，旧的滚动位置带不过来。</summary>
    private async void OnWebViewNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess || !AutoScrollToEnd || Core is null)
        {
            return;
        }

        try
        {
            await Core.ExecuteScriptAsync(ResultScroll.ScrollToEndScript).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"结果自动贴底失败：{ex}");
        }
    }

}
