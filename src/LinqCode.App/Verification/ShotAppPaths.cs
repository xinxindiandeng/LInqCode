using System.IO;
using LinqCode.Platform.Abstractions;

namespace LinqCode.App.Verification;

/// <summary>离屏门禁专用的路径根：连接仓库、设置、编译缓存全都落在临时目录。</summary>
/// <remarks>
/// 【为什么不能复用 <c>WindowsAppPaths</c>】那次验收会跑真实查询，还可能写入连接与设置。
/// 落到用户目录的后果是：跑一次门禁就多几个指向临时库的连接，而库在结束时被删掉 ——
/// 用户下次打开界面看到一堆打不开的空库。隔离后被验收的数据与真实数据互不污染。
/// </remarks>
internal sealed class ShotAppPaths(string root) : IAppPaths
{
    public string RoamingAppData { get; } = Path.Combine(root, "roaming");

    public string LocalAppData { get; } = Path.Combine(root, "local");

    public string Temp { get; } = Path.Combine(root, "temp");

    public string RecoveryDirectory => Path.Combine(LocalAppData, "Recovery");

    public string CompileCacheDirectory => Path.Combine(LocalAppData, "Cache", "compile");

    public string LogDirectory => Path.Combine(LocalAppData, "Logs");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(RoamingAppData);
        Directory.CreateDirectory(LocalAppData);
        Directory.CreateDirectory(Temp);
        Directory.CreateDirectory(RecoveryDirectory);
        Directory.CreateDirectory(CompileCacheDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}
