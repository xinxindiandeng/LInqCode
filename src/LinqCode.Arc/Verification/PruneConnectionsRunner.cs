using LinqCode.Arc.Services;
using LinqCode.Arc.Services.Connections;
using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.Arc.Verification;

/// <summary>
/// <c>--prune-connections</c>：清掉数据源文件已不存在的 SQLite 连接，退出码 0 表示跑完。
/// </summary>
/// <remarks>
/// 存在的理由：这类记录是「连接还在、库已删」的残留（离屏验收每次会造一个），
/// 界面上能点，但批量清理写在界面上就没法用来收拾一台已经堆满的机器。
/// 退出码只表达「清理过程没出错」；清了几条由调用方读连接仓库对比，不靠猜。
/// </remarks>
internal static class PruneConnectionsRunner
{
    public static int Run()
    {
        // 与界面同一套组合根：清理走的就是用户点「清理失效连接」时那条路径。
        using var provider = ArcComposition.Create(new ArcStartupOptions
        {
            PluginsEnabled = false,
            Post = action => action(),
        });

        var connections = provider.GetRequiredService<ArcConnectionService>();
        connections.PruneUnreachableAsync().GetAwaiter().GetResult();
        return 0;
    }
}
