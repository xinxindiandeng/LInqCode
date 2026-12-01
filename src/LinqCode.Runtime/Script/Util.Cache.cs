using System.Runtime.CompilerServices;
using System.Text.Json;
using LinqCode.Abstractions.Storage;

namespace LINQPad;

public static partial class Util
{
    // 结果缓存：把「一次很贵的取数」按调用位置记账，下次运行直接读文件。
    // 与内存字典的区别在于跨运行有效 —— 脚本重启一次就是一次新进程，内存缓存等于没有。
    private static readonly JsonSerializerOptions CacheJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>缓存一次取数的结果，命中时不再调用 <paramref name="dataFetcher"/>。</summary>
    /// <param name="dataFetcher">真正的取数函数；只在未命中时执行。</param>
    /// <param name="key">
    /// 缓存键。默认用「脚本文件 + 行号」定位调用点 —— 同一个 <c>Util.Cache</c> 调用点天然共用一个键，
    /// 不用人为起名；要跨脚本共享同一份缓存时才显式给键。
    /// </param>
    /// <param name="timeToLive">过期时间；<see langword="null"/> 表示不过期（只能靠 <paramref name="forceRefresh"/> 或删文件）。</param>
    /// <param name="forceRefresh">忽略已有缓存，重新取一次并覆盖。</param>
    /// <param name="sourceFile">调用方文件；由编译器填入，用来构造默认键。</param>
    /// <param name="sourceLine">调用方行号；同上。</param>
    /// <remarks>
    /// 【缓存的是什么】值的 JSON 文本。所以要求 <typeparamref name="T"/> 能被
    /// <see cref="JsonSerializer"/> 序列化；序列化失败时<b>不写缓存</b>并照常返回本次结果 ——
    /// 缓存是优化，不该因为「类型不可序列化」把脚本弄挂。
    /// <para>
    /// 缓存目录：<c>%LOCALAPPDATA%/LinqCode/ScriptCache</c>。与 <c>Util.SaveString</c> 的目录分开，
    /// 这样「清缓存」不会顺手删掉用户存的状态。
    /// </para>
    /// </remarks>
    public static T Cache<T>(
        Func<T> dataFetcher,
        string? key = null,
        TimeSpan? timeToLive = null,
        bool forceRefresh = false,
        [CallerFilePath] string sourceFile = "",
        [CallerLineNumber] int sourceLine = 0)
    {
        ArgumentNullException.ThrowIfNull(dataFetcher);

        var effectiveKey = EffectiveKey(key, sourceFile, sourceLine);
        if (TryReadCached<T>(effectiveKey, timeToLive, forceRefresh, out var cached))
        {
            return cached;
        }

        var value = dataFetcher();
        TryWriteCached(effectiveKey, value);
        return value;
    }

    /// <summary>缓存一次取数的结果，并回报「本次是否命中缓存」。</summary>
    public static T Cache<T>(Func<T> dataFetcher, string key, ref bool fromCache)
    {
        var (value, cached) = CacheWithFlag(dataFetcher, key, timeToLive: null, forceRefresh: false);
        fromCache = cached;
        return value;
    }

    /// <summary>带过期时间的缓存，并回报「本次是否命中缓存」。</summary>
    public static T Cache<T>(Func<T> dataFetcher, string key, TimeSpan timeToLive, ref bool fromCache)
    {
        var (value, cached) = CacheWithFlag(dataFetcher, key, timeToLive, forceRefresh: false);
        fromCache = cached;
        return value;
    }

    /// <summary>异步版：取数函数本身是异步的（HTTP、数据库）。</summary>
    public static async Task<T> CacheAsync<T>(
        Func<Task<T>> dataFetcher,
        string? key = null,
        TimeSpan? timeToLive = null,
        bool forceRefresh = false,
        [CallerFilePath] string sourceFile = "",
        [CallerLineNumber] int sourceLine = 0)
    {
        ArgumentNullException.ThrowIfNull(dataFetcher);

        var effectiveKey = EffectiveKey(key, sourceFile, sourceLine);
        if (TryReadCached<T>(effectiveKey, timeToLive, forceRefresh, out var cached))
        {
            return cached;
        }

        var value = await dataFetcher().ConfigureAwait(false);
        TryWriteCached(effectiveKey, value);
        return value;
    }

    /// <summary>异步版，并回报「本次是否命中缓存」。</summary>
    /// <remarks>
    /// 【为什么不标 <see langword="async"/>】<c>ref</c> 参数不能被异步状态机捕获，
    /// 只能「先把结果拿到手，再回写 <paramref name="fromCache"/>」。
    /// 这里的等待是同步阻塞的，安全性靠内部全程 <c>ConfigureAwait(false)</c> 保证：
    /// 没有续体要回到被阻塞的上下文，也就没有死锁面。
    /// 需要真正异步（且不需要 <c>fromCache</c>）时用不带 <c>ref</c> 的重载。
    /// </remarks>
    public static Task<T> CacheAsync<T>(Func<Task<T>> dataFetcher, string key, ref bool fromCache)
    {
        var (value, cached) = CacheAsyncCore(dataFetcher, key, timeToLive: null, forceRefresh: false);
        fromCache = cached;
        return Task.FromResult(value);
    }

    /// <summary>异步 + 过期时间，并回报「本次是否命中缓存」。</summary>
    public static Task<T> CacheAsync<T>(
        Func<Task<T>> dataFetcher,
        string key,
        TimeSpan timeToLive,
        ref bool fromCache)
    {
        var (value, cached) = CacheAsyncCore(dataFetcher, key, timeToLive, forceRefresh: false);
        fromCache = cached;
        return Task.FromResult(value);
    }

    /// <summary>同步路径的「取 + 回报命中」实现。</summary>
    private static (T Value, bool FromCache) CacheWithFlag<T>(
        Func<T> dataFetcher,
        string key,
        TimeSpan? timeToLive,
        bool forceRefresh)
    {
        ArgumentNullException.ThrowIfNull(dataFetcher);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (TryReadCached<T>(key, timeToLive, forceRefresh, out var cached))
        {
            return (cached, true);
        }

        var value = dataFetcher();
        TryWriteCached(key, value);
        return (value, false);
    }

    /// <summary>异步路径的「取 + 回报命中」实现；同步阻塞在调用点（见上一条注释）。</summary>
    private static (T Value, bool FromCache) CacheAsyncCore<T>(
        Func<Task<T>> dataFetcher,
        string key,
        TimeSpan? timeToLive,
        bool forceRefresh)
    {
        ArgumentNullException.ThrowIfNull(dataFetcher);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (TryReadCached<T>(key, timeToLive, forceRefresh, out var cached))
        {
            return (cached, true);
        }

        var value = dataFetcher().ConfigureAwait(false).GetAwaiter().GetResult();
        TryWriteCached(key, value);
        return (value, false);
    }

    /// <summary>默认键：调用点位置。<paramref name="sourceFile"/> 为空时退化成「script:行号」。</summary>
    private static string EffectiveKey(string? key, string sourceFile, int sourceLine) =>
        !string.IsNullOrWhiteSpace(key)
            ? key
            : (string.IsNullOrEmpty(sourceFile) ? "script" : Path.GetFileName(sourceFile))
              + ":" + sourceLine.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>读缓存；未命中、过期、内容坏掉都返回 <see langword="null"/>。</summary>
    /// <remarks>
    /// 【坏文件为什么当未命中】缓存文件可能被手改、可能被上一个版本用不同的
    /// <c>JsonSerializerOptions</c> 写过。此时「重新取一次」永远是对的；
    /// 抛异常只会让脚本在「缓存坏了」这种无关痛痒的原因下失败。
    /// </remarks>
    private static bool TryReadCached<T>(string key, TimeSpan? timeToLive, bool forceRefresh, out T value)
    {
        // 用 out 而不是「返回 T?」：无约束泛型的 T? 对值类型不成立，
        // `T = int` 时命不命中都返回 0，调用点根本分不出「缓存里存的就是 0」和「没命中」。
        value = default!;

        if (forceRefresh)
        {
            return false;
        }

        var path = StatePath("ScriptCache", key, ".json");
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var envelope = JsonSerializer.Deserialize<CacheEnvelope>(AtomicFile.ReadAllText(path), CacheJson);
            if (envelope?.Payload is null)
            {
                return false;
            }

            if (timeToLive is { } limit && DateTimeOffset.UtcNow - envelope.Timestamp > limit)
            {
                return false;
            }

            var restored = JsonSerializer.Deserialize<T>(envelope.Payload, CacheJson);
            if (restored is null)
            {
                return false;
            }

            value = restored;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>写缓存；类型不可序列化或写盘失败时静默跳过（本次结果仍然正确）。</summary>
    private static void TryWriteCached<T>(string key, T value)
    {
        try
        {
            var payload = JsonSerializer.Serialize(value, CacheJson);
            var envelope = JsonSerializer.Serialize(
                new CacheEnvelope(key, DateTimeOffset.UtcNow, payload),
                CacheJson);
            AtomicFile.WriteAllText(StatePath("ScriptCache", key, ".json"), envelope);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException)
        {
            // 缓存是优化：写不进去就不写，调用方拿到的值本身是对的。
        }
    }

    /// <summary>缓存文件的外壳：时间戳用于 TTL 判定，键用于「换键后旧文件不误命中」的排查。</summary>
    private sealed record CacheEnvelope(string Key, DateTimeOffset Timestamp, string Payload);
}
