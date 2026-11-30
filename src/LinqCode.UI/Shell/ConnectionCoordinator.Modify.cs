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
    // 增删改与清理：对话框交互 + 刷新司机列表 + 清理连不上的条目。
    /// <summary>插件加载后重算可用驱动：内置驱动打底，插件驱动去重追加。</summary>
    public void RefreshDrivers(IEnumerable<ConnectionDriverOption> pluginDrivers)
    {
        _drivers.Clear();
        _drivers.AddRange(_services.BaseDrivers);
        foreach (var driver in pluginDrivers)
        {
            if (_drivers.All(option => !string.Equals(option.Id, driver.Id, StringComparison.OrdinalIgnoreCase)))
            {
                _drivers.Add(new ConnectionDriverOption(driver.Id, driver.Name));
            }
        }
    }

    public void Add()
    {
        if (_services.Repository is not { } repository)
        {
            return;
        }

        var dialog = new ConnectionDialog(_drivers, repository, null, _services.Tester)
        {
            Owner = Application.Current?.MainWindow,
        };

        if (dialog.ShowDialog() == true)
        {
            Reload(dialog.SavedConnection?.Id);
            _host.RefreshSchema();
        }
    }

    public void Edit()
    {
        if (_services.Repository is not { } repository || _host.SelectedConnection is not { } selected)
        {
            return;
        }

        var dialog = new ConnectionDialog(_drivers, repository, selected, _services.Tester)
        {
            Owner = Application.Current?.MainWindow,
        };

        if (dialog.ShowDialog() == true)
        {
            Reload(dialog.SavedConnection?.Id);
            _host.RefreshSchema();
        }
    }

    public async Task DeleteAsync()
    {
        if (_services.Repository is not { } repository || _host.SelectedConnection is not { } selected)
        {
            return;
        }

        var answer = MessageBox.Show(
            _services.Localizer.Format("Schema.ConfirmDelete", selected.Name),
            _services.Localizer["App.Title"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        await repository.DeleteAsync(selected.Id).ConfigureAwait(true);
        _host.SchemaLoader?.Invalidate();
        Reload();
        _host.RefreshSchema();
    }

    /// <summary>
    /// 批量移除数据源文件已不存在的 SQLite 连接，返回移除条数。
    /// </summary>
    /// <remarks>
    /// 判定用 <see cref="ConnectionSource"/>，与 Arc 侧同一份：这类记录通常来自离屏验收与临时库，
    /// 库里早没了，只剩连接定义指向空路径。远端驱动不参与，本地判不了可达性。
    /// </remarks>
    public async Task<int> PruneUnreachableAsync()
    {
        if (_services.Repository is not { } repository)
        {
            return 0;
        }

        var stale = repository.Connections.Where(ConnectionSource.IsMissing).ToArray();
        if (stale.Length == 0)
        {
            _host.StatusText = _services.Localizer["Schema.PruneNone"];
            return 0;
        }

        var answer = MessageBox.Show(
            _services.Localizer.Format("Schema.ConfirmPrune", stale.Length),
            _services.Localizer["App.Title"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return 0;
        }

        foreach (var info in stale)
        {
            await repository.DeleteAsync(info.Id).ConfigureAwait(true);
        }

        _host.SchemaLoader?.Invalidate();
        Reload();
        _host.RefreshSchema();
        _host.StatusText = _services.Localizer.Format("Schema.PruneResult", stale.Length);
        return stale.Length;
    }
}
