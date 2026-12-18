using System.Data.Common;
using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Connections;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Drivers.EFCore;
using LinqCode.Drivers.EFCore.Database;
using LinqCode.Runtime.Connections;

namespace LinqCode.Arc.Services.Connections;

public sealed partial class ArcConnectionService
{
    // 数据库文件：新建、打开、登记、样例库兜底。登记与唯一命名必须同片。
    /// <summary>新建 SQLite 文件并登记成连接，与 WPF 的「新建数据库」行为一致。</summary>
    public async Task<ArcConnection> CreateDatabaseAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = SqliteDatabase.Create(path);
        return await RegisterDatabaseAsync(fullPath, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>打开已有 SQLite 文件并登记成连接；同一文件已登记时直接复用。</summary>
    public async Task<ArcConnection> OpenDatabaseAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            var message = ArcLocalizationHub.Current?.Format("Schema.MissingFile", fullPath)
                ?? $"数据库文件不存在：{fullPath}";
            throw new FileNotFoundException(message, fullPath);
        }

        return await RegisterDatabaseAsync(fullPath, cancellationToken).ConfigureAwait(true);
    }

    private async Task<ArcConnection> RegisterDatabaseAsync(string path, CancellationToken cancellationToken)
    {
        var connectionString = $"Data Source={path}";

        var existingInfo = _repository.Connections.FirstOrDefault(info =>
            string.Equals(info.DriverId, SqliteDriver.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(info.ConnectionString, connectionString, StringComparison.OrdinalIgnoreCase));
        if (existingInfo is not null)
        {
            var existing = Find(existingInfo.Id);
            if (existing is not null)
            {
                return existing;
            }
        }

        var info = existingInfo ?? new ConnectionInfo
        {
            Name = UniqueName(Path.GetFileNameWithoutExtension(path)),
            DriverId = SqliteDriver.Id,
            ConnectionString = connectionString,
        };

        await _repository.SaveAsync(info, cancellationToken: cancellationToken).ConfigureAwait(true);
        var stored = _repository.FindById(info.Id) ?? info;
        var projection = Find(stored.Id);
        if (projection is not null)
        {
            projection.Update(stored);
            return projection;
        }

        projection = new ArcConnection(stored);
        Connections.Add(projection);
        return projection;
    }

    private void EnsureSampleConnection()
    {
        SampleDatabasePath = SampleDatabase.EnsureCreated(_sampleDirectory);
        if (_repository.FindByName(SampleConnectionName) is not null)
        {
            return;
        }

        var sample = new ConnectionInfo
        {
            Name = SampleConnectionName,
            DriverId = SqliteDriver.Id,
            ConnectionString = $"Data Source={SampleDatabasePath}",
        };
        sample.Tags.Add("sample");
        _repository.SaveAsync(sample).GetAwaiter().GetResult();
    }
}
