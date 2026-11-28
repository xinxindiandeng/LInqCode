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

    private async Task LoadAsync(int? selectIndex = null)
    {
        _servers = _settings.Current.ToList();
        IReadOnlyList<AiMcpServerStatus> statuses = [];
        if (_runtime is not null)
        {
            try
            {
                statuses = await _runtime.GetStatusAsync(CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                SetStatus(exception.Message, error: true);
            }
        }

        _suppressSelection = true;
        try
        {
            var batch = new List<McpRow>();
            foreach (var server in _servers)
            {
                var status = statuses.FirstOrDefault(item =>
                    string.Equals(item.Id, server.Id, StringComparison.OrdinalIgnoreCase));
                batch.Add(new McpRow(server, status, _toolCountFormat));
            }

            _rows.ReplaceAll(batch);

            ServerList.SelectedIndex = _rows.Count == 0
                ? -1
                : selectIndex is { } index && index >= 0 && index < _rows.Count ? index : 0;
        }
        finally
        {
            _suppressSelection = false;
        }

        SyncFromSelection();
        EmptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SetStatus(
            string.Format(CultureInfo.CurrentCulture, _loadedFormat, _rows.Count, _settings.FilePath),
            error: false);
    }

    /// <summary>把左侧选中项灌进右侧表单；<see cref="_editingId"/> 是保存时的替换键。</summary>
    private void SyncFromSelection()
    {
        if (ServerList.SelectedItem is not McpRow row)
        {
            _editingId = null;
            ToolList.ItemsSource = null;
            ApplyDraft(new AiMcpServerDraft());
            return;
        }

        _editingId = row.Config.Id;
        ApplyDraft(AiMcpServerDraft.From(row.Config));
        ToolList.ItemsSource = row.Tools;
    }

    private void ApplyDraft(AiMcpServerDraft draft)
    {
        _suppressTransport = true;
        try
        {
            NameBox.Text = draft.Name;
            TransportBox.SelectedIndex = draft.IsStdio ? 0 : 1;
            CommandBox.Text = draft.Command;
            ArgumentsBox.Text = draft.ArgumentsText;
            WorkingDirectoryBox.Text = draft.WorkingDirectory;
            EndpointBox.Text = draft.Endpoint;
            EnabledBox.IsChecked = draft.Enabled;
        }
        finally
        {
            _suppressTransport = false;
        }

        UpdateTransportVisibility();
    }

    private AiMcpServerDraft CollectDraft() => new()
    {
        // 编辑已有服务器时沿用原 ID：ID 参与工具名前缀与审批指纹，改它等于换一个服务器。
        Id = _editingId ?? string.Empty,
        Name = NameBox.Text,
        Transport = SelectedTransport(),
        Command = CommandBox.Text,
        ArgumentsText = ArgumentsBox.Text,
        WorkingDirectory = WorkingDirectoryBox.Text,
        Endpoint = EndpointBox.Text,
        Enabled = EnabledBox.IsChecked == true,
    };

    private string SelectedTransport()
    {
        if (TransportBox.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            return tag;
        }

        return AiMcpTransport.Stdio;
    }

    private void UpdateTransportVisibility()
    {
        var stdio = string.Equals(
            SelectedTransport(),
            AiMcpTransport.Stdio,
            StringComparison.OrdinalIgnoreCase);
        var visible = stdio ? Visibility.Visible : Visibility.Collapsed;
        StdioPanel.Visibility = visible;
        ArgumentsPanel.Visibility = visible;
        WorkingDirectoryPanel.Visibility = visible;
        EndpointPanel.Visibility = stdio ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTransportChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressTransport)
        {
            return;
        }

        UpdateTransportVisibility();
    }

    private void OnServerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection)
        {
            return;
        }

        SyncFromSelection();
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        _editingId = null;
        _suppressSelection = true;
        ServerList.SelectedItem = null;
        _suppressSelection = false;
        ApplyDraft(new AiMcpServerDraft());
        ToolList.ItemsSource = null;
        NameBox.Focus();
        SetStatus(L("Dialog.AI.McpNewHint", "Fill in the form, then click Save."), error: false);
    }

    private async void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_editingId))
        {
            SetStatus(L("Dialog.AI.McpNoSelection", "Select a server first."), error: true);
            return;
        }

        var removedId = _editingId;
        var next = _servers
            .Where(server => !string.Equals(server.Id, removedId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (!await PersistAsync(next).ConfigureAwait(true))
        {
            return;
        }

        if (_runtime is not null)
        {
            try
            {
                await _runtime.StopAsync(removedId, CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                SetStatus(exception.Message, error: true);
                return;
            }
        }

        _editingId = null;
        await LoadAsync().ConfigureAwait(true);
        SetStatus(
            string.Format(CultureInfo.CurrentCulture, _removedFormat, removedId),
            error: false);
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (await SaveDraftAsync().ConfigureAwait(true))
        {
            SetStatus(L("Dialog.AI.McpSaved", "Configuration saved."), error: false);
        }
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        if (_runtime is null)
        {
            SetStatus(L("Dialog.AI.Unavailable", "AI module is not available."), error: true);
            return;
        }

        // TestAsync 按 ID 从已保存的配置里查服务器，所以必须先落盘再测。
        if (!await SaveDraftAsync().ConfigureAwait(true))
        {
            return;
        }

        if (string.IsNullOrEmpty(_editingId))
        {
            SetStatus(L("Dialog.AI.McpNoSelection", "Select a server first."), error: true);
            return;
        }

        SetStatus(L("Dialog.AI.McpTesting", "Connecting…"), error: false);
        try
        {
            var result = await _runtime.TestAsync(_editingId, CancellationToken.None)
                .ConfigureAwait(true);
            SetStatus(result.Message, error: !result.Success);
            if (result.Success)
            {
                await LoadAsync(ServerList.SelectedIndex).ConfigureAwait(true);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus(exception.Message, error: true);
        }
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        var index = ServerList.SelectedIndex;
        await LoadAsync(index).ConfigureAwait(true);
    }

    private void OnBrowseCommandClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L("Dialog.AI.McpCommand", "Command"),
            Filter = "Executable (*.exe)|*.exe|All files (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            CommandBox.Text = dialog.FileName;
        }
    }

    private void OnBrowseWorkingDirectoryClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L("Dialog.AI.McpWorkingDirectory", "Working directory"),
        };
        if (dialog.ShowDialog(this) == true)
        {
            WorkingDirectoryBox.Text = dialog.FolderName;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private async Task<bool> SaveDraftAsync()
    {
        var draft = CollectDraft();
        if (draft.Validate() is { } error)
        {
            SetStatus(error, error: true);
            return false;
        }

        var updated = draft.ToConfig();
        var next = AiMcpServerDraft.Upsert(_servers, updated, _editingId);
        var index = IndexOf(next, updated);
        if (!await PersistAsync(next).ConfigureAwait(true))
        {
            return false;
        }

        // 配置变了就让运行时断开旧连接：否则改了启动命令，仍在跑的是上一个进程。
        if (_runtime is not null)
        {
            try
            {
                await _runtime.ReloadAsync(CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                SetStatus(exception.Message, error: true);
            }
        }

        await LoadAsync(index).ConfigureAwait(true);
        return true;
    }

    private async Task<bool> PersistAsync(IReadOnlyList<AiMcpServerConfig> servers)
    {
        try
        {
            await _settings.SaveAsync(servers, CancellationToken.None).ConfigureAwait(true);
            return true;
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            SetStatus(exception.Message, error: true);
            return false;
        }
    }

    private static int IndexOf(IReadOnlyList<AiMcpServerConfig> servers, AiMcpServerConfig target)
    {
        for (var index = 0; index < servers.Count; index++)
        {
            if (ReferenceEquals(servers[index], target))
            {
                return index;
            }
        }

        return Math.Max(0, servers.Count - 1);
    }

    private void SetStatus(string text, bool error)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? FindBrush("ErrorBrush", Brushes.IndianRed)
            : FindBrush("MutedForegroundBrush", Brushes.Gray);
    }

    private Brush FindBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    /// <summary>列表行：配置 + 运行时状态；状态只用于展示，不会因展示而触发连接。</summary>
    private sealed class McpRow
    {
        public McpRow(
            AiMcpServerConfig config,
            AiMcpServerStatus? status,
            CompositeFormat toolCountFormat)
        {
            Config = config;
            Tools = status?.Tools ?? [];
            var state = status?.State ?? AiMcpServerState.Stopped;
            IsError = state == AiMcpServerState.Failed;
            Subtitle = string.Join(
                " · ",
                config.Transport,
                config.Enabled
                    ? L("Dialog.AI.McpState.On", "enabled")
                    : L("Dialog.AI.McpState.Off", "disabled"),
                StateLabel(state),
                status?.Error is { Length: > 0 } reason
                    ? reason
                    : string.Format(CultureInfo.CurrentCulture, toolCountFormat, Tools.Count));
        }

        public AiMcpServerConfig Config { get; }

        public IReadOnlyList<AiMcpToolInfo> Tools { get; }

        public string Title => Config.Name;

        public string Subtitle { get; }

        public bool IsError { get; }

        private static string StateLabel(AiMcpServerState state) => state switch
        {
            AiMcpServerState.Starting => L("Dialog.AI.McpState.Starting", "starting"),
            AiMcpServerState.Ready => L("Dialog.AI.McpState.Ready", "connected"),
            AiMcpServerState.Failed => L("Dialog.AI.McpState.Failed", "failed"),
            _ => L("Dialog.AI.McpState.Stopped", "stopped"),
        };
    }
}
