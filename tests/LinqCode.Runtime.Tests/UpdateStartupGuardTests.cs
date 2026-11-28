using LinqCode.Runtime.Updates;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>启动失败回滚：指针回退、坏版本入回收区、提示只消费一次。</summary>
public sealed class UpdateStartupGuardTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-startup-guard-" + Guid.NewGuid().ToString("N"));

    public UpdateStartupGuardTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void RollbackSwitchesToPreviousVersionAndMovesFailedDirectory()
    {
        CreateVersion("1.0.0");
        CreateVersion("2.0.0");
        WritePointer(UpdateInstaller.CurrentPointer, "2.0.0");
        WritePointer(UpdateInstaller.PreviousPointer, "1.0.0");

        UpdateStartupGuard.Rollback(_dir, "2.0.0");

        Assert.Equal("1.0.0", UpdateInstaller.ReadPointer(_dir, UpdateInstaller.CurrentPointer));
        Assert.Null(UpdateInstaller.ReadPointer(_dir, UpdateInstaller.PreviousPointer));
        Assert.False(Directory.Exists(Path.Combine(_dir, "versions", "2.0.0")));
        Assert.True(Directory.Exists(Path.Combine(_dir, "versions", "1.0.0")));
        Assert.Equal("2.0.0", UpdateStartupGuard.ConsumeRollbackNotice(_dir));
    }

    [Fact]
    public void RollbackClearsPointerWhenNoUsablePreviousVersion()
    {
        CreateVersion("2.0.0");
        WritePointer(UpdateInstaller.CurrentPointer, "2.0.0");
        WritePointer(UpdateInstaller.PreviousPointer, "1.0.0"); // 目录不存在，不能当回退目标

        UpdateStartupGuard.Rollback(_dir, "2.0.0");

        Assert.Null(UpdateInstaller.ReadPointer(_dir, UpdateInstaller.CurrentPointer));
        Assert.Equal("2.0.0", UpdateStartupGuard.ConsumeRollbackNotice(_dir));
    }

    [Fact]
    public void RollbackNoticeIsConsumedOnce()
    {
        WritePointer(UpdateInstaller.CurrentPointer, "2.0.0");

        UpdateStartupGuard.Rollback(_dir, "2.0.0", deleteDirectory: false);

        Assert.Equal("2.0.0", UpdateStartupGuard.ConsumeRollbackNotice(_dir));
        Assert.Null(UpdateStartupGuard.ConsumeRollbackNotice(_dir));
    }

    private void CreateVersion(string version)
    {
        var directory = Path.Combine(_dir, "versions", version);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "LinqCode.exe"), version);
    }

    private void WritePointer(string name, string value) =>
        File.WriteAllText(Path.Combine(_dir, name), value);
}
