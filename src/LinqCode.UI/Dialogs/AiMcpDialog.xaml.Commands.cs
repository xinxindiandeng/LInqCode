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
    // 按钮：新增、删除、保存、自检、刷新、浏览命令、浏览目录、关闭。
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
}
