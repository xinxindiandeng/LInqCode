using System.Runtime.InteropServices;
using System.Windows;
using LinqCode.Abstractions.Connections;
using LinqCode.UI.Dialogs;

namespace LinqCode.UI.Shell;

/// <summary>连接级的小动作：重命名、复位名称、复制数据库名称。</summary>
/// <remarks>
/// 与 <see cref="ConnectionCoordinator"/> 分开，避免把那个已经很大的协调器再撑大；
/// 每个动作都很薄——对话框 + 一次仓库保存 + 一次重载。
/// </remarks>
internal sealed class ConnectionMaintenance
{
    private readonly IConnectionHost _host;
    private readonly ConnectionServices _services;
    private readonly Action<Guid?> _reload;

    public ConnectionMaintenance(IConnectionHost host, ConnectionServices services, Action<Guid?> reload)
    {
        _host = host;
        _services = services;
        _reload = reload;
    }

    public bool CanUse => _services.Repository is not null && _host.SelectedConnection is not null;

    /// <summary>重命名当前连接；取消、名字没变或为空都不写盘。</summary>
    public async Task RenameAsync()
    {
        if (_services.Repository is not { } repository || _host.SelectedConnection is not { } selected)
        {
            return;
        }

        var dialog = new RenameDialog(
            selected.Name,
            _services.Localizer["Schema.RenameConnection"],
            _services.Localizer["Schema.RenamePrompt"])
        {
            Owner = Application.Current?.MainWindow,
        };

        if (dialog.ShowDialog() == true)
        {
            await ApplyAsync(repository, selected, dialog.NewName).ConfigureAwait(true);
        }
    }

    /// <summary>把名字复位成连接串里的数据库名；推断不出来时提示，不改名。</summary>
    public async Task ResetNameAsync()
    {
        if (_services.Repository is not { } repository || _host.SelectedConnection is not { } selected)
        {
            return;
        }

        if (ConnectionNaming.Suggest(selected) is not { } suggested)
        {
            _host.StatusText = _services.Localizer["Schema.NameNotDerivable"];
            return;
        }

        await ApplyAsync(repository, selected, suggested).ConfigureAwait(true);
    }

    /// <summary>复制数据库名到剪贴板；推断不出来就复制当前连接名。</summary>
    public void CopyDatabaseName()
    {
        if (_host.SelectedConnection is not { } selected)
        {
            return;
        }

        var name = ConnectionNaming.Suggest(selected) ?? selected.Name;
        try
        {
            Clipboard.SetText(name);
            _host.StatusText = _services.Localizer.Format("Schema.DatabaseNameCopied", name);
        }
        catch (COMException ex)
        {
            // 剪贴板被别的进程占着：不崩，只把原因写到状态栏。
            _host.StatusText = ex.Message;
        }
    }

    private async Task ApplyAsync(IConnectionRepository repository, ConnectionInfo selected, string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0 || string.Equals(trimmed, selected.Name, StringComparison.Ordinal))
        {
            return;
        }

        var copy = selected.Clone();
        copy.Name = trimmed;
        await repository.SaveAsync(copy).ConfigureAwait(true);

        // 标签头存的是显示名，不跟着改就会一直挂着旧名字。
        _host.SelectedTab?.SetHeaderConnection(selected.Id.ToString("D"), trimmed);
        _host.SchemaLoader?.Invalidate();
        _reload(selected.Id);
        _host.RefreshSchema();
        _host.StatusText = _services.Localizer.Format("Schema.ConnectionRenamed", trimmed);
    }
}
