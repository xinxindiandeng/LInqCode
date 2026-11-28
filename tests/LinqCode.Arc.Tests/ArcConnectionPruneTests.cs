using LinqCode.Abstractions.Connections;
using LinqCode.Arc.Services;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Platform;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 失效连接清理：验收残留的那类「连接还在、库已删」的记录要能被一次性收掉。
/// </summary>
public sealed class ArcConnectionPruneTests
{
    [Fact]
    public async Task PruneRemovesConnectionsWhoseFileIsGone()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-arc-prune-" + Guid.NewGuid().ToString("N"));
        try
        {
            var platform = new ArcPlatformServices(appRoot: root);
            await using var provider = ArcComposition.Create(new ArcStartupOptions
            {
                Platform = platform,
                PluginsEnabled = false,
                CacheRoot = platform.Paths.CompileCacheDirectory,
                WorkingDirectory = root,
                Post = action => action(),
            });

            var connections = provider.GetRequiredService<ArcConnectionService>();
            var sample = connections.FindByName(ArcConnectionService.SampleConnectionName);
            Assert.NotNull(sample);
            Assert.False(sample.IsMissing);

            // 造一条「文件已经被删」的 SQLite 连接，等价于 --shot 留下的 lp-arc-shot-* 残留。
            var stale = await connections.SaveAsync(new ConnectionInfo
            {
                Name = "gone-database",
                DriverId = KnownDrivers.Sqlite,
                ConnectionString = $"Data Source={Path.Combine(root, "gone.db")}",
            });
            Assert.True(stale.IsMissing);

            var removed = await connections.PruneUnreachableAsync();

            Assert.Equal(1, removed);
            Assert.Null(connections.Find(stale.Id));
            // 示例库文件还在，不能被顺手清掉。
            Assert.NotNull(connections.FindByName(ArcConnectionService.SampleConnectionName));
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public async Task PruneKeepsRemoteConnections()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-arc-prune-" + Guid.NewGuid().ToString("N"));
        try
        {
            var platform = new ArcPlatformServices(appRoot: root);
            await using var provider = ArcComposition.Create(new ArcStartupOptions
            {
                Platform = platform,
                PluginsEnabled = false,
                CacheRoot = platform.Paths.CompileCacheDirectory,
                WorkingDirectory = root,
                Post = action => action(),
            });

            var connections = provider.GetRequiredService<ArcConnectionService>();
            var remote = await connections.SaveAsync(new ConnectionInfo
            {
                Name = "remote-sql",
                DriverId = KnownDrivers.SqlServer,
                ConnectionString = "Server=127.0.0.1;Database=Lp;User Id=sa",
            });

            var removed = await connections.PruneUnreachableAsync();

            Assert.Equal(0, removed);
            Assert.NotNull(connections.Find(remote.Id));
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public async Task PruneRemovesVerificationArtifactsEvenWhenFileStillExists()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-arc-prune-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var platform = new ArcPlatformServices(appRoot: root);
            await using var provider = ArcComposition.Create(new ArcStartupOptions
            {
                Platform = platform,
                PluginsEnabled = false,
                CacheRoot = platform.Paths.CompileCacheDirectory,
                WorkingDirectory = root,
                Post = action => action(),
            });

            var connections = provider.GetRequiredService<ArcConnectionService>();

            // 关键点：库文件还在。只看「文件缺失」清不掉这类残留，必须靠名字前缀识别。
            var dbPath = Path.Combine(
                root,
                ArcConnectionService.VerificationDatabasePrefix + Guid.NewGuid().ToString("N") + ".db");
            File.WriteAllText(dbPath, string.Empty);

            var artifact = await connections.SaveAsync(new ConnectionInfo
            {
                Name = Path.GetFileNameWithoutExtension(dbPath),
                DriverId = KnownDrivers.Sqlite,
                ConnectionString = $"Data Source={dbPath}",
            });
            Assert.False(artifact.IsMissing);
            Assert.True(artifact.IsVerificationArtifact);

            var removed = await connections.PruneUnreachableAsync();

            Assert.Equal(1, removed);
            Assert.Null(connections.Find(artifact.Id));
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // SQLite 句柄还开着时留给系统清理。
        }
    }
}
