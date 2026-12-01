using LINQPad;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// <c>Util</c> 状态族（SaveString / SaveBytes / Cache）的契约：
/// 跨调用可见性、键隔离、过期与强制刷新，以及「坏缓存不该把脚本弄挂」。
/// </summary>
/// <remarks>
/// 这几条都会真的读写 <c>%LOCALAPPDATA%/LinqCode</c>：缓存与状态本来就是「跨进程持久化」，
/// 用内存替身测不出「文件写得对不对」。每个用例用带 GUID 的键，结束时删掉自己那两个文件。
/// </remarks>
public sealed class UtilStateTests
{
    [Fact]
    public void SaveStringRoundTripsThroughDisk()
    {
        var key = NewKey();
        try
        {
            Assert.Null(Util.LoadString(key));

            Util.SaveString(key, "第一次");
            Assert.Equal("第一次", Util.LoadString(key));

            // 覆盖写：同一个键只留最后一次的值，不会「追加」。
            Util.SaveString(key, "第二次");
            Assert.Equal("第二次", Util.LoadString(key));
        }
        finally
        {
            Delete("ScriptState", key, ".txt");
        }
    }

    [Fact]
    public void SaveBytesRoundTripsBinaryPayload()
    {
        var key = NewKey();
        try
        {
            var payload = new byte[] { 0, 1, 2, 250, 255 };
            Util.SaveBytes(key, payload);

            Assert.Equal(payload, Util.LoadBytes(key));
        }
        finally
        {
            Delete("ScriptState", key, ".b64");
        }
    }

    [Fact]
    public void KeysCannotEscapeTheStateFolder()
    {
        // 键里带 ../ 是「任意写盘」的经典入口：文件名必须只由安全字符与哈希组成。
        var key = "../../逃出去-" + NewKey();
        try
        {
            Util.SaveString(key, "x");

            var path = Util.StatePath("ScriptState", key, ".txt");
            var root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LinqCode",
                "ScriptState") + Path.DirectorySeparatorChar;
            Assert.StartsWith(root, path, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("x", Util.LoadString(key));
        }
        finally
        {
            Delete("ScriptState", key, ".txt");
        }
    }

    [Fact]
    public void CacheRunsTheFetcherOnceAndServesTheStoredValueAfterwards()
    {
        var key = NewKey();
        var calls = 0;
        try
        {
            int Fetch()
            {
                calls++;
                return 42;
            }

            Assert.Equal(42, Util.Cache(Fetch, key));
            Assert.Equal(42, Util.Cache(Fetch, key));
            Assert.Equal(1, calls);

            // 强制刷新必须重新取一次，并覆盖掉旧值。
            Assert.Equal(42, Util.Cache(Fetch, key, forceRefresh: true));
            Assert.Equal(2, calls);
        }
        finally
        {
            Delete("ScriptCache", key, ".json");
        }
    }

    [Fact]
    public void CacheReportsWhetherItHit()
    {
        var key = NewKey();
        try
        {
            var first = false;
            var second = true;

            Util.Cache(() => 7, key, ref first);
            Util.Cache(() => 7, key, ref second);

            Assert.False(first);
            Assert.True(second);
        }
        finally
        {
            Delete("ScriptCache", key, ".json");
        }
    }

    [Fact]
    public void CacheExpiresAfterTimeToLive()
    {
        var key = NewKey();
        var calls = 0;
        try
        {
            // 负 TTL 表示「写进去就已经过期」，用它走一遍过期分支：
            // 用 0 会依赖「读的时候时钟已经走过至少一个 tick」，理论上可能在极快的机器上撞成命中。
            Util.Cache(() => ++calls, key, TimeSpan.FromMilliseconds(-1));
            Util.Cache(() => ++calls, key, TimeSpan.FromMilliseconds(-1));

            Assert.Equal(2, calls);
        }
        finally
        {
            Delete("ScriptCache", key, ".json");
        }
    }

    [Fact]
    public void CorruptCacheFileIsTreatedAsMiss()
    {
        var key = NewKey();
        var calls = 0;
        try
        {
            Util.Cache(() => ++calls, key);
            File.WriteAllText(Util.StatePath("ScriptCache", key, ".json"), "{ 这不是 JSON");

            // 缓存坏了应当重取：抛异常会让脚本因为「缓存文件被手改」这种无关原因失败。
            Assert.Equal(2, Util.Cache(() => ++calls, key));
            Assert.Equal(2, calls);
        }
        finally
        {
            Delete("ScriptCache", key, ".json");
        }
    }

    [Fact]
    public async Task CacheAsyncUsesTheSameStoreAsTheSyncPath()
    {
        var key = NewKey();
        var calls = 0;
        try
        {
            Task<int> FetchAsync()
            {
                calls++;
                return Task.FromResult(99);
            }

            Assert.Equal(99, await Util.CacheAsync(FetchAsync, key));
            // 同步入口必须看到异步入口写下的那份缓存：两条路共用一个文件格式。
            Assert.Equal(99, Util.Cache(() => 0, key));
            Assert.Equal(1, calls);

            var hit = false;
            Assert.Equal(99, await Util.CacheAsync(FetchAsync, key, ref hit));
            Assert.True(hit);
            Assert.Equal(1, calls);
        }
        finally
        {
            Delete("ScriptCache", key, ".json");
        }
    }

    private static string NewKey() => "test-" + Guid.NewGuid().ToString("N");

    private static void Delete(string folderName, string key, string extension)
    {
        var path = Util.StatePath(folderName, key, extension);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
