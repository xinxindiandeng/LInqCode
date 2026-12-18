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
    // 连通性测试与唯一命名：测试要报出「为什么连不上」，命名要避免同名覆盖。
    /// <summary>试连接。传入新输入的密码时用它，否则沿用仓库里的 secret:// 引用。</summary>
    public async Task<ArcConnectionTestResult> TestAsync(
        ConnectionInfo connection,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (EfCoreDrivers.Find(connection.DriverId) is not EfCoreDriverBase driver)
        {
            var hub = ArcLocalizationHub.Current;
            var message = hub?.Format("Schema.DriverNotInstalled", connection.DriverId)
                ?? $"未安装驱动：{connection.DriverId}";
            return new ArcConnectionTestResult(false, message);
        }

        var probe = connection.Clone();
        if (!string.IsNullOrEmpty(password))
        {
            probe.ConnectionString = WithPassword(probe.ConnectionString, password);
            probe.PasswordRef = null;
        }
        else if (!string.IsNullOrEmpty(probe.PasswordRef))
        {
            var resolved = await ConnectionResolver
                .ResolveAsync(probe, _secrets, cancellationToken)
                .ConfigureAwait(false);
            probe.ConnectionString = resolved.ConnectionString;
            probe.PasswordRef = null;
        }

        var result = driver.TestConnectionDetailed(probe);
        if (result.Success)
        {
            return new ArcConnectionTestResult(true,
                ArcLocalizationHub.Current?["Dialog.Connection.TestSucceeded"] ?? "连接成功。");
        }

        var failure = result.Error is null
            ? ArcLocalizationHub.Current?["Schema.ConnectionFailed"] ?? "连接失败。"
            : ArcLocalizationHub.Current?.Format("Dialog.Connection.TestFailed", result.Error)
                ?? $"连接失败：{result.Error}";
        return new ArcConnectionTestResult(false, failure);
    }

    private string UniqueName(string baseName)
    {
        var name = string.IsNullOrWhiteSpace(baseName) ? "database" : baseName;
        if (_repository.FindByName(name) is null)
        {
            return name;
        }

        for (var index = 2; ; index++)
        {
            var candidate = string.Format(CultureInfo.InvariantCulture, "{0} ({1})", name, index);
            if (_repository.FindByName(candidate) is null)
            {
                return candidate;
            }
        }
    }
}
