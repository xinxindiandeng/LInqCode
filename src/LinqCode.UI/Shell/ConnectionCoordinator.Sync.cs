using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Schema;
using LinqCode.Core.Queries;
using LinqCode.Localization;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Schema;
using Microsoft.Win32;

namespace LinqCode.UI.Shell;

internal sealed partial class ConnectionCoordinator
{
    // 同步：仓储 → 列表 → 页签三向对齐。_syncing 防重入，三段落一处就会来回抖动。
    public void Reload(Guid? selectId = null)
    {
        // 清空/重建期间 ComboBox 会把 SelectedItem=null 回写，必须整体屏蔽回写回路。
        _syncing = true;
        try
        {
            _host.Connections.Clear();
            if (_services.Repository is { } repository)
            {
                foreach (var connection in repository.Connections)
                {
                    _host.Connections.Add(connection);
                }

                _host.SelectedConnection = selectId is { } id
                    ? _host.Connections.FirstOrDefault(connection => connection.Id == id)
                    : _host.Connections.FirstOrDefault();
            }
            else
            {
                _host.SelectedConnection = null;
            }
        }
        finally
        {
            _syncing = false;
        }

        var repo = _services.Repository;
        if (repo is null)
        {
            return;
        }

        SyncFromTab(_host.SelectedTab);

        if (repo.LastWarnings.Count > 0)
        {
            _host.StatusText = repo.LastWarnings[0];
        }
    }

    /// <summary>标签页切换时把其头部声明的连接同步到连接选择器。</summary>
    public void SyncFromTab(QueryTabViewModel? tab)
    {
        var header = tab?.Document.Header.Connection;
        var matched = header is null ? null : Find(header);
        _syncing = true;
        try
        {
            _host.SelectedConnection = matched;
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>用户在连接选择器里改了连接，写回当前标签页头部。</summary>
    public void SyncToSelectedTab(ConnectionInfo? connection)
    {
        if (_host.SelectedTab is not { } tab)
        {
            return;
        }

        if (connection is null)
        {
            tab.SetHeaderConnection(null, null);
            return;
        }

        var id = connection.Id == Guid.Empty ? null : connection.Id.ToString("D");
        var header = tab.Document.Header.Connection;
        if (header is not null
            && string.Equals(header.Id, id, StringComparison.OrdinalIgnoreCase)
            && string.Equals(header.DisplayName, connection.Name, StringComparison.Ordinal))
        {
            return;
        }

        tab.SetHeaderConnection(id, connection.Name);
    }
}
