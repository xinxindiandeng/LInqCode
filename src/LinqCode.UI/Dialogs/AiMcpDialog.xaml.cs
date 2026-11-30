using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// MCP 服务器管理：只编辑配置，不在这里直接建立连接。
/// 保存后调用一次运行时重载，让改了命令/端点的服务器断开旧进程，下次使用时重新审批。
/// </summary>
public partial class AiMcpDialog : Window
{
    private readonly IAiMcpSettingsService _settings;
    private readonly IAiMcpService? _runtime;
    private readonly BulkObservableCollection<McpRow> _rows = [];
    private readonly CompositeFormat _loadedFormat;
    private readonly CompositeFormat _removedFormat;
    private readonly CompositeFormat _toolCountFormat;

    private List<AiMcpServerConfig> _servers = [];
    private string? _editingId;
    private bool _suppressSelection;
    private bool _suppressTransport;

    public AiMcpDialog(IAiMcpSettingsService settings, IAiMcpService? runtime = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _settings = settings;
        _runtime = runtime;
        _loadedFormat = CompositeFormat.Parse(L(
            "Dialog.AI.McpLoaded",
            "{0} server(s) · configuration: {1}"));
        _removedFormat = CompositeFormat.Parse(L("Dialog.AI.McpRemoved", "Removed {0}."));
        _toolCountFormat = CompositeFormat.Parse(L("Dialog.AI.McpToolCount", "{0} tool(s)"));
        ServerList.ItemsSource = _rows;

        // 没有运行时端口时只能改配置：把测试按钮关掉，比点了弹「不可用」更明确。
        if (_runtime is null)
        {
            TestButton.IsEnabled = false;
        }

        Loaded += async (_, _) => await LoadAsync().ConfigureAwait(true);
    }

    private static string L(string key, string fallback) =>
        LocalizationHub.Current?[key] ?? fallback;

    private void SetStatus(string text, bool error)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? FindBrush("ErrorBrush", Brushes.IndianRed)
            : FindBrush("MutedForegroundBrush", Brushes.Gray);
    }

    private Brush FindBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
}
