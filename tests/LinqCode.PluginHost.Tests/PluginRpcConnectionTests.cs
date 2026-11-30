using LinqCode.Protocol;
using LinqCode.Protocol.Plugins;
using Xunit;

namespace LinqCode.PluginHost.Tests;

/// <summary>
/// 进程插件管道名的 Unix socket 路径预算。
/// </summary>
/// <remarks>
/// 回归：管道名原来是 <c>lp-host-plugin-</c> + 32 位 GUID（共 47 字符）。Unix 上它落成
/// <c>$TMPDIR/CoreFxPipe_&lt;name&gt;</c>，而 <c>sun_path</c> 只容 104 字节：
/// Linux 的 <c>/tmp</c> 加起来 64 字节没事，macOS 的 <c>/var/folders/xx/xxxxxxxx/T/</c>
/// 加起来 106 字节就溢出。CI 上的表现是 macOS 的进程插件用例在 0.8 秒内全红、Linux 全绿，
/// 很容易被当成「插件实现的 bug」。缩短到 8 字节随机（16 hex）后为 90 字节。
/// </remarks>
public sealed class PluginRpcConnectionTests
{
    [Theory]
    // TMPDIR 长度, 管道名长度, 是否放得下（上限 104，含结尾 NUL）
    [InlineData(5, 47, true)]   // Linux /tmp + 旧名字：5 + 11 + 47 + 1 = 64
    [InlineData(47, 47, false)] // macOS TMPDIR + 旧名字：47 + 11 + 47 + 1 = 106
    [InlineData(47, 31, true)]  // macOS TMPDIR + 新名字：47 + 11 + 31 + 1 = 90
    public void BudgetDependsOnTempPathLength(int tempLength, int nameLength, bool fits)
    {
        Assert.Equal(fits, PluginRpcConnection.FitsUnixSocketPath(new string('x', nameLength), tempLength));
    }

    [Fact]
    public void CurrentTempDirectoryFitsTheShortenedPluginPipeName()
    {
        // 生产实际用的形状：PipePrefix + "plugin-" + 16 hex = 31 字符。
        var pipeName = ProtocolConstants.PipePrefix + "plugin-" + new string('a', 16);

        Assert.True(
            PluginRpcConnection.FitsUnixSocketPath(pipeName),
            $"当前 TMPDIR({Path.GetTempPath().Length}) 放不下 {pipeName.Length} 字符的管道名");
    }
}
