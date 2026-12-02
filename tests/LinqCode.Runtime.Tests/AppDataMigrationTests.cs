using LinqCode.Core.Storage;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 品牌改名数据目录迁移的回归测试：保证「旧目录搬成新目录」「目标已存在不覆盖」
/// 「源不存在不抛」三条契约，迁移失败不能挡住程序启动。
/// </summary>
public sealed class AppDataMigrationTests
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "linqcode-migrate-" + Guid.NewGuid().ToString("N"));

    private string Source => Path.Combine(_root, "Lp");

    private string Target => Path.Combine(_root, "LinqCode");

    [Fact]
    public void MovesSourceIntoNewFolder()
    {
        var settings = Path.Combine(Source, "settings.json");
        Directory.CreateDirectory(Source);
        File.WriteAllText(settings, "{\"v\":1}");

        try
        {
            AppDataMigration.MigrateDirectory(Source, Target);

            Assert.False(Directory.Exists(Source));
            Assert.Equal("{\"v\":1}", File.ReadAllText(Path.Combine(Target, "settings.json")));
        }
        finally
        {
            DeleteRoot();
        }
    }

    [Fact]
    public void KeepsExistingTargetUntouched()
    {
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Target);
        File.WriteAllText(Path.Combine(Source, "old.json"), "old");
        File.WriteAllText(Path.Combine(Target, "new.json"), "new");

        try
        {
            AppDataMigration.MigrateDirectory(Source, Target);

            Assert.True(File.Exists(Path.Combine(Source, "old.json")));
            Assert.Equal("new", File.ReadAllText(Path.Combine(Target, "new.json")));
        }
        finally
        {
            DeleteRoot();
        }
    }

    [Fact]
    public void MissingSourceIsNoOp()
    {
        AppDataMigration.MigrateDirectory(Source, Target);

        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public void RewritesLegacyConnectionPaths()
    {
        Directory.CreateDirectory(Target);
        var file = Path.Combine(Target, "connections.json");
        var stalePrefix = Source.Replace("\\", "\\\\", StringComparison.Ordinal) + "\\\\";
        File.WriteAllText(file, $"{{\"connectionString\":\"Data Source={stalePrefix}samples\\\\sample.db\"}}");

        try
        {
            AppDataMigration.RepairStoredConnectionPaths(_root, null);

            var text = File.ReadAllText(file);
            Assert.DoesNotContain(stalePrefix, text);
            Assert.Contains(Target.Replace("\\", "\\\\", StringComparison.Ordinal) + "\\\\samples\\\\sample.db", text);
        }
        finally
        {
            DeleteRoot();
        }
    }

    /// <summary>
    /// Arc 的连接仓库在 <c>arc\</c> 子目录下：只修根目录那份时，Arc 打开示例库仍报 SQLite error 14。
    /// </summary>
    [Fact]
    public void RewritesLegacyPathsInNestedConnectionStores()
    {
        var arcDir = Path.Combine(Target, "arc");
        Directory.CreateDirectory(arcDir);
        var file = Path.Combine(arcDir, "connections.json");
        var stalePrefix = Source.Replace("\\", "\\\\", StringComparison.Ordinal) + "\\\\";
        File.WriteAllText(file, $"{{\"connectionString\":\"Data Source={stalePrefix}arc\\\\samples\\\\sample.db\"}}");

        try
        {
            AppDataMigration.RepairStoredConnectionPaths(_root, null);

            var text = File.ReadAllText(file);
            Assert.DoesNotContain(stalePrefix, text);
            Assert.Contains(
                Target.Replace("\\", "\\\\", StringComparison.Ordinal) + "\\\\arc\\\\samples\\\\sample.db",
                text);
        }
        finally
        {
            DeleteRoot();
        }
    }

    /// <summary>
    /// 修复完成后写标记，之后启动不再全树扫描：Host 每次查询启动都调用这里，常驻递归枚举是纯浪费。
    /// </summary>
    [Fact]
    public void SkipsRescanWhenMarkerExists()
    {
        Directory.CreateDirectory(Target);
        try
        {
            // 第一次调用完成扫描并写标记。
            AppDataMigration.RepairStoredConnectionPaths(_root, null);

            var file = Path.Combine(Target, "connections.json");
            var stalePrefix = Source.Replace("\\", "\\\\", StringComparison.Ordinal) + "\\\\";
            File.WriteAllText(file, $"{{\"connectionString\":\"Data Source={stalePrefix}samples\\\\sample.db\"}}");

            AppDataMigration.RepairStoredConnectionPaths(_root, null);

            Assert.Contains(stalePrefix, File.ReadAllText(file));
        }
        finally
        {
            DeleteRoot();
        }
    }

    private void DeleteRoot()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
