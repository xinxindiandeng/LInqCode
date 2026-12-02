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
        if (WebView.CoreWebView2 is null || _webViewEventsAttached == attach)
        {
            return;
        }

        _webViewEventsAttached = attach;
        if (attach)
        {
            WebView.CoreWebView2.NavigationCompleted += OnWebViewNavigationCompleted;
            WebView.CoreWebView2.WebMessageReceived += OnWebViewMessageReceived;
        }
        else
        {
            WebView.CoreWebView2.NavigationCompleted -= OnWebViewNavigationCompleted;
            WebView.CoreWebView2.WebMessageReceived -= OnWebViewMessageReceived;
        }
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
                "LinqCode",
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

    /// <summary>导航完成后补一次「贴底」：刷新出来的是新文档，旧的滚动位置带不过来。</summary>
    private async void OnWebViewNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess || !AutoScrollToEnd || WebView.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            await WebView.CoreWebView2.ExecuteScriptAsync(ResultScroll.ScrollToEndScript).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"结果自动贴底失败：{ex}");
        }
    }

}
