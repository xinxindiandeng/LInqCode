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
    // 数据库文件：新建、打开、登记、唯一命名。登记路径一定要过唯一命名，否则会覆盖同名连接。
    /// <summary>新建 SQLite 文件并登记成连接；文件路径以 Data Source 写入连接串。</summary>
    public async Task CreateDatabaseAsync()
    {
        if (!CanCreateDatabase)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = _services.Localizer["Schema.NewDatabase"],
            Filter = "SQLite (*.db;*.sqlite)|*.db;*.sqlite|All files (*.*)|*.*",
            DefaultExt = ".db",
            FileName = "database.db",
            AddExtension = true,
            OverwritePrompt = true,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var path = _services.CreateDatabaseFile!(dialog.FileName);
            await RegisterDatabaseAsync(path).ConfigureAwait(true);
            _host.StatusText = _services.Localizer.Format("Schema.DatabaseCreated", path);
        }
        catch (Exception ex)
        {
            _host.StatusText = _services.Localizer.Format("Schema.DatabaseCreateFailed", ex.Message);
        }
    }

    /// <summary>打开已有 SQLite 文件并登记成连接。</summary>
    public async Task OpenDatabaseAsync()
    {
        if (!CanOpenDatabase)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = _services.Localizer["Schema.OpenDatabase"],
            Filter = "SQLite (*.db;*.sqlite;*.db3)|*.db;*.sqlite;*.db3|All files (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            await RegisterDatabaseAsync(dialog.FileName).ConfigureAwait(true);
            _host.StatusText = _services.Localizer.Format("Schema.DatabaseOpened", dialog.FileName);
        }
        catch (Exception ex)
        {
            _host.StatusText = _services.Localizer.Format("Schema.DatabaseOpenFailed", ex.Message);
        }
    }

    private async Task RegisterDatabaseAsync(string path)
    {
        var repository = _services.Repository!;
        var driverId = _services.TableData!.DriverId;
        var connectionString = $"Data Source={path}";

        var existing = repository.Connections.FirstOrDefault(connection =>
            string.Equals(connection.DriverId, driverId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(connection.ConnectionString, connectionString, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            Reload(existing.Id);
            _host.RefreshSchema();
            return;
        }

        var connection = new ConnectionInfo
        {
            Name = UniqueName(repository, Path.GetFileNameWithoutExtension(path)),
            DriverId = driverId,
            ConnectionString = connectionString,
        };

        await repository.SaveAsync(connection).ConfigureAwait(true);
        _host.SchemaLoader?.Invalidate();
        Reload(connection.Id);
        _host.RefreshSchema();
    }

    private static string UniqueName(IConnectionRepository repository, string baseName)
    {
        var name = string.IsNullOrWhiteSpace(baseName) ? "database" : baseName;
        if (repository.FindByName(name) is null)
        {
            return name;
        }

        for (var index = 2; ; index++)
        {
            var candidate = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} ({1})", name, index);
            if (repository.FindByName(candidate) is null)
            {
                return candidate;
            }
        }
    }
}
