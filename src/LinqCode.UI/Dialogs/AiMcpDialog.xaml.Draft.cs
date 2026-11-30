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

public partial class AiMcpDialog : Window
{
    // 载入与草稿：列表 ←→ 右侧表单的双向搬运。_suppressSelection 防重入，改一处要连着另一处看。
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
}
