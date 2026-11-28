using LinqCode.Arc.Services.Platform;
using LinqCode.Platform.Abstractions;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 便携版平台实现：能力标注要诚实、目录要跟着 appRoot 走、单实例不靠命名互斥体。
/// </summary>
/// <remarks>
/// 这一层是「界面跨平台」的地基：只要它还只依赖 BCL，<c>LinqCode.Arc</c> 就能编译成 <c>net10.0</c>。
/// 所以这里断言的重点不是功能多寡，而是「没做的东西有没有假装做了」——
/// 假装一次（比如把口令写进普通文件、或用注册表做单实例）就会在非 Windows 上直接崩。
/// </remarks>
public sealed class ArcPlatformServicesTests
{
    [Fact]
    public void CapabilitiesOnlyClaimWhatIsImplemented()
    {
        var platform = new ArcPlatformServices(appRoot: TempRoot());

        Assert.Equal(
            PlatformCapabilities.SingleInstance | PlatformCapabilities.SystemTheme,
            platform.Capabilities);

        // 这几项要么需要 DPAPI/Keychain，要么需要 WebView 运行时，要么需要 IPC：一个都没做，就不能报。
        Assert.Equal(PlatformCapabilities.None, platform.Capabilities & PlatformCapabilities.SecureStorage);
        Assert.Equal(PlatformCapabilities.None, platform.Capabilities & PlatformCapabilities.WebView);
        Assert.Equal(PlatformCapabilities.None, platform.Capabilities & PlatformCapabilities.TrayIcon);
    }

    [Fact]
    public async Task PasswordStoreRefusesToPretendItCanPersist()
    {
        var platform = new ArcPlatformServices(appRoot: TempRoot());

        // 没有 DPAPI / Keychain 时把口令写进文件等于降级成明文，所以如实报告「存不住」。
        Assert.False(platform.Passwords.IsAvailable);

        // 但仍要在这一次会话里可用：否则接数据库时会变成「连不上」而不是「下次要重输」。
        await platform.Passwords.SetAsync("conn", "secret", CancellationToken.None);
        Assert.Equal("secret", await platform.Passwords.GetAsync("conn", CancellationToken.None));
        await platform.Passwords.DeleteAsync("conn", CancellationToken.None);
        Assert.Null(await platform.Passwords.GetAsync("conn", CancellationToken.None));
    }

    [Fact]
    public void ThemeIsAProbeNotACachedValue()
    {
        var dark = false;
        var platform = new ArcPlatformServices(isDarkMode: () => dark, appRoot: TempRoot());

        // 每次读都问一次：主题切换在运行时发生，缓存住就会一直返回旧值。
        Assert.False(platform.Theme.IsDarkMode);
        dark = true;
        Assert.True(platform.Theme.IsDarkMode);
    }

    [Fact]
    public void AppRootTakesOverBothDataDirectories()
    {
        var root = TempRoot();
        var platform = new ArcPlatformServices(appRoot: root);

        // 便携根目录必须同时接管本地与漫游：只接管一半的话，插件状态仍会落到用户配置目录。
        Assert.Equal(root, platform.Paths.LocalAppData);
        Assert.Equal(Path.Combine(root, "roaming"), platform.Paths.RoamingAppData);
        Assert.StartsWith(root, platform.Paths.CompileCacheDirectory, StringComparison.Ordinal);
        Assert.StartsWith(root, platform.Paths.LogDirectory, StringComparison.Ordinal);
        Assert.StartsWith(root, platform.Paths.RecoveryDirectory, StringComparison.Ordinal);
    }

    [Fact]
    public void SingleInstanceUsesAFileLockNotANamedMutex()
    {
        var lockPath = Path.Combine(TempRoot(), "instance.lock");
        using var first = new ArcSingleInstance(lockPath);
        using var second = new ArcSingleInstance(lockPath);

        Assert.True(first.TryAcquire());
        Assert.True(first.IsPrimary);

        // 第二个实例拿不到独占句柄：这一招三个系统都成立，不需要命名互斥体（Windows 专有）。
        Assert.False(second.TryAcquire());
        Assert.False(second.IsPrimary);

        // 没接 IPC：转发启动参数如实返回 false，而不是假装送到了。
        Assert.False(second.TryNotifyPrimary(["a.linq"]));
    }

    [Fact]
    public void FileDialogsReturnNullUntilTheContractGoesAsync()
    {
        var platform = new ArcPlatformServices(appRoot: TempRoot());

        // Avalonia 的文件对话框是异步的 StorageProvider；契约还是同步签名，这里就不塞假实现。
        Assert.Null(platform.FileDialogs.PickOpenFile("打开", "*.linq"));
        Assert.Null(platform.FileDialogs.PickSaveFile("保存", "*.linq", "Query1.linq"));
    }

    /// <summary>每个用例一个独立临时根目录，互不干扰，也不会碰到真实用户目录。</summary>
    private static string TempRoot() =>
        Path.Combine(Path.GetTempPath(), "lp-arc-test-" + Guid.NewGuid().ToString("N"));
}
