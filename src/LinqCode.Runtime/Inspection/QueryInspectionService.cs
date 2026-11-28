using LinqCode.Abstractions.Inspection;

namespace LinqCode.Runtime.Inspection;

public sealed class QueryInspectionService : IQueryInspectionService
{
    private const int MaxCachedInspections = 8;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(5);

    private readonly NativeInspectionClient _native;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);

    public QueryInspectionService(
        string? hostPath = null,
        TimeSpan? nativeTimeout = null,
        TimeProvider? timeProvider = null)
    {
        _native = new NativeInspectionClient(hostPath, nativeTimeout);
        _time = timeProvider ?? TimeProvider.System;
    }

    public QueryInspection Inspect(string assemblyPath)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            return QueryInspector.Inspect(assemblyPath);
        }

        var file = new FileInfo(assemblyPath);
        if (!file.Exists)
        {
            return QueryInspector.Inspect(assemblyPath);
        }

        // 产物可能被同名覆盖，键同时包含写入时间与长度，避免返回过期视图。
        var key = string.Concat(
            file.FullName,
            "|",
            file.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "|",
            file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var now = _time.GetUtcNow();

        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var cached) && now - cached.StoredAt < CacheLifetime)
            {
                return cached.Inspection;
            }
        }

        var inspection = QueryInspector.Inspect(assemblyPath);

        lock (_gate)
        {
            PruneExpired(now);
            while (_cache.Count >= MaxCachedInspections)
            {
                var oldest = _cache.MinBy(pair => pair.Value.StoredAt).Key;
                _cache.Remove(oldest);
            }

            _cache[key] = new CacheEntry(inspection, now);
        }

        return inspection;
    }

    public Task<NativeInspectionResult> InspectNativeAsync(
        string assemblyPath,
        IReadOnlyList<int> metadataTokens,
        CancellationToken cancellationToken) =>
        _native.InspectAsync(assemblyPath, metadataTokens, cancellationToken);

    public string DumpSyntax(string code) => SyntaxTreeDumper.Dump(code);

    public string DumpExpression(string code) => SyntaxTreeDumper.DumpExpression(code);

    public SyntaxTreeSnapshot BuildSyntaxTree(string code) => SyntaxTreeBuilder.Build(code);

    private void PruneExpired(DateTimeOffset now)
    {
        foreach (var key in _cache
                     .Where(pair => now - pair.Value.StoredAt >= CacheLifetime)
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            _cache.Remove(key);
        }
    }

    private sealed record CacheEntry(QueryInspection Inspection, DateTimeOffset StoredAt);
}
