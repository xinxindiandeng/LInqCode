using System.Text.Json;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Runtime.QueryFiles;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class QueryFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-qf-" + Guid.NewGuid().ToString("N"));

    public QueryFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string RecentPath => Path.Combine(_dir, "recent.json");

    private string RecoveryDirectory => Path.Combine(_dir, "recovery");

    [Fact]
    public void RecentFilesDropMissingEntries()
    {
        var service = new QueryFileService(RecentPath);
        var first = CreateFile("a.linq");
        var second = CreateFile("b.linq");

        service.AddRecentFile(first);
        service.AddRecentFile(second);
        File.Delete(first);

        var recent = service.LoadRecentFiles();

        Assert.Equal(new[] { second }, recent);
        var persisted = File.ReadAllText(RecentPath);
        Assert.DoesNotContain("a.linq", persisted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("b.linq", persisted, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RecentFilesDeduplicateByPath()
    {
        var service = new QueryFileService(RecentPath);
        var file = CreateFile("same.linq");

        service.AddRecentFile(file);
        service.AddRecentFile(file);
        service.AddRecentFile(file.ToUpperInvariant());

        Assert.Single(service.LoadRecentFiles());
    }

    /// <summary>读路径移到锁外之后，并发的「读 + 加」必须仍收敛到同一份列表。</summary>
    /// <remarks>
    /// 这里守的是「旧快照后落盘」那条线：LoadRecentFiles 在锁外读出内容、算出剪枝结果，
    /// 写回时若不再核对盘上内容，就会把并发 AddRecentFile 刚插入的条目顶掉。
    /// 断言的是最终不变量（该在的在、该没的没），不针对具体交错顺序——交错不可控，
    /// 但任何一轮跑出「added 丢了」都说明核对被写坏了。
    /// </remarks>
    [Fact]
    public async Task ConcurrentReadAndAddKeepTheListConsistent()
    {
        var service = new QueryFileService(RecentPath);
        var kept = CreateFile("keep.linq");
        var added = CreateFile("added.linq");
        var deleted = CreateFile("deleted.linq");
        service.AddRecentFile(kept);
        service.AddRecentFile(deleted);
        // 删掉之后第一次读必然要走「剪枝 + 写回」，让读写在同一段时间里真正重叠。
        File.Delete(deleted);

        using var start = new ManualResetEventSlim();
        var writer = Task.Run(() =>
        {
            start.Wait();
            for (var i = 0; i < 60; i++)
            {
                service.AddRecentFile(added);
            }
        });
        var reader = Task.Run(() =>
        {
            start.Wait();
            for (var i = 0; i < 60; i++)
            {
                _ = service.LoadRecentFiles();
            }
        });
        start.Set();
        await Task.WhenAll(writer, reader);

        var recent = service.LoadRecentFiles();
        Assert.Contains(kept, recent);
        Assert.Contains(added, recent);
        Assert.DoesNotContain(deleted, recent);
    }

    /// <summary>「最近文件」加了读盘缓存之后，外部删掉的文件必须立刻消失。</summary>
    /// <remarks>
    /// 这条守的是缓存边界：只缓存「读文件 + 反序列化 + 归一化」，不缓存「文件还在不在」。
    /// 一旦把剪枝结果一起缓存，recent.json 一个字节都没变，缓存永远命中，
    /// 被删掉的文件就会一直挂在菜单上——点下去才报「文件不存在」。
    /// </remarks>
    [Fact]
    public void DeletingAFileIsVisibleImmediatelyEvenWhileCached()
    {
        var service = new QueryFileService(RecentPath);
        var stale = CreateFile("stale.linq");
        var kept = CreateFile("kept.linq");
        service.AddRecentFile(stale);
        service.AddRecentFile(kept);

        // 第一次读：读盘 + 建缓存。顺序按「最近添加在前」：[kept, stale]。
        Assert.Equal(new[] { kept, stale }, service.LoadRecentFiles());

        // 只删文件，不动 recent.json —— 时间戳与长度都没变，缓存仍然有效。
        File.Delete(stale);

        Assert.Equal(new[] { kept }, service.LoadRecentFiles());
    }

    /// <summary>绕过本服务改写 recent.json（另一个进程、手工编辑）后，下一次读必须反映新内容。</summary>
    /// <remarks>
    /// 时间戳显式推到未来，是为了让「读盘与改写落在同一个文件系统时间粒度内」也不再漏检：
    /// 缓存用「修改时间 + 长度」判失效，同长度改写只靠时间戳区分，这条正是那处的回归。
    /// </remarks>
    [Fact]
    public void RewritingRecentFileOutsideTheServiceIsPickedUp()
    {
        var service = new QueryFileService(RecentPath);
        var first = CreateFile("a.linq");
        service.AddRecentFile(first);
        Assert.Equal(new[] { first }, service.LoadRecentFiles());

        var second = CreateFile("b.linq");
        File.WriteAllText(RecentPath, JsonSerializer.Serialize(new[] { second, first }));
        File.SetLastWriteTimeUtc(RecentPath, DateTime.UtcNow.AddSeconds(5));

        Assert.Equal(new[] { second, first }, service.LoadRecentFiles());
    }

    /// <summary>缓存不能掩盖「盘上内容坏了」：换了内容的损坏文件要如实读成空列表。</summary>
    /// <remarks>
    /// 如果失效判断只看了长度而没看时间戳，这条会拿到缓存里的旧列表并「看起来正常」——
    /// 那才是最坏的形态：文件损坏却毫无提示，用户以为一切正常。
    /// </remarks>
    [Fact]
    public void CorruptReplacementIsNotMaskedByCache()
    {
        var service = new QueryFileService(RecentPath);
        var file = CreateFile("a.linq");
        service.AddRecentFile(file);
        Assert.Single(service.LoadRecentFiles());

        File.WriteAllText(RecentPath, "{ 这不是 JSON");
        File.SetLastWriteTimeUtc(RecentPath, DateTime.UtcNow.AddSeconds(5));

        Assert.Empty(service.LoadRecentFiles());
    }

    [Fact]
    public async Task RecoveryRoundTripPreservesHeaderAndCode()    {
        var service = new RecoveryService(RecoveryDirectory);
        var document = new QueryDocument(
            new QueryHeader { Kind = QueryKind.Statements, RuntimeVersion = "9.0" },
            "var value = 42;",
            hadHeader: true);
        var snapshot = RecoverySnapshot.FromDocument("q1", null, document, isDirty: true, DateTimeOffset.Now);

        await service.SaveAsync(snapshot, CancellationToken.None);
        var recovered = await service.TryRecoverAsync(CancellationToken.None);

        var item = Assert.Single(recovered);
        Assert.Equal("q1", item.QueryId);
        Assert.Null(item.Path);
        Assert.Equal("var value = 42;", item.Text);
        Assert.Contains("Statements", item.HeaderXml, StringComparison.Ordinal);

        var parsed = QueryDocument.Parse(item.HeaderXml + Environment.NewLine + item.Text);
        Assert.Equal(QueryKind.Statements, parsed.Header.Kind);
        Assert.Equal("9.0", parsed.Header.RuntimeVersion);
        Assert.Equal("var value = 42;", parsed.Code);

        await service.DeleteAsync("q1", CancellationToken.None);
        Assert.Empty(await service.TryRecoverAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RecoveryOffersSnapshotWhenFileIsMissing()
    {
        var service = new RecoveryService(RecoveryDirectory);
        var path = Path.Combine(_dir, "deleted.linq");
        var snapshot = RecoverySnapshot.FromDocument(
            "q2",
            path,
            new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false),
            isDirty: true,
            DateTimeOffset.Now.AddHours(-1));

        await service.SaveAsync(snapshot, CancellationToken.None);

        Assert.Single(await service.TryRecoverAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RecoverySkipsSnapshotOlderThanSavedFile()
    {
        var service = new RecoveryService(RecoveryDirectory);
        var path = CreateFile("saved.linq");
        var snapshot = RecoverySnapshot.FromDocument(
            "q3",
            path,
            new QueryDocument(new QueryHeader(), "old", hadHeader: false),
            isDirty: true,
            DateTimeOffset.UtcNow.AddHours(-1));

        await service.SaveAsync(snapshot, CancellationToken.None);

        Assert.Empty(await service.TryRecoverAsync(CancellationToken.None));
    }

    [Fact]
    public async Task DismissedSnapshotIsNotOfferedAgain()
    {
        var service = new RecoveryService(RecoveryDirectory);
        var snapshot = RecoverySnapshot.FromDocument(
            "q4",
            null,
            new QueryDocument(new QueryHeader(), "x", hadHeader: false),
            isDirty: true,
            DateTimeOffset.Now);

        await service.SaveAsync(snapshot, CancellationToken.None);
        await service.DismissAsync("q4", CancellationToken.None);

        Assert.Empty(await service.TryRecoverAsync(CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(RecoveryDirectory, "q4.json")));
    }

    [Fact]
    public async Task HandWrittenSnapshotIsRecoverable()
    {
        Directory.CreateDirectory(RecoveryDirectory);
        var json = """
            {
                "savedAt": "2026-11-12T01:56:31.4386905+08:00",
                "version": 1,
                "text": "\"recovered-ok\"",
                "header": "\u003cQuery Kind=\"Statements\" /\u003e",
                "queryId": "demorec1",
                "path": null,
                "isDirty": true
            }
            """;
        await File.WriteAllTextAsync(Path.Combine(RecoveryDirectory, "demorec1.json"), json);

        var recovered = await new RecoveryService(RecoveryDirectory).TryRecoverAsync(CancellationToken.None);

        var item = Assert.Single(recovered);
        Assert.Equal("demorec1", item.QueryId);
        Assert.Equal("\"recovered-ok\"", QueryDocument.Parse(item.HeaderXml + Environment.NewLine + item.Text).Code);
    }

    [Fact]
    public async Task CorruptSnapshotIsRemoved()
    {
        var service = new RecoveryService(RecoveryDirectory);
        Directory.CreateDirectory(RecoveryDirectory);
        var path = Path.Combine(RecoveryDirectory, "bad.json");
        await File.WriteAllTextAsync(path, "{ not json", CancellationToken.None);

        Assert.Empty(await service.TryRecoverAsync(CancellationToken.None));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task CleanupExpiredRemovesOldSnapshots()
    {
        var service = new RecoveryService(RecoveryDirectory);
        var old = RecoverySnapshot.FromDocument(
            "old",
            null,
            new QueryDocument(new QueryHeader(), "old", hadHeader: false),
            isDirty: true,
            DateTimeOffset.Now.AddDays(-8));
        var fresh = RecoverySnapshot.FromDocument(
            "fresh",
            null,
            new QueryDocument(new QueryHeader(), "fresh", hadHeader: false),
            isDirty: true,
            DateTimeOffset.Now);

        await service.SaveAsync(old, CancellationToken.None);
        await service.SaveAsync(fresh, CancellationToken.None);

        service.CleanupExpired(DateTimeOffset.Now, TimeSpan.FromDays(7));

        Assert.False(File.Exists(Path.Combine(RecoveryDirectory, "old.json")));
        Assert.True(File.Exists(Path.Combine(RecoveryDirectory, "fresh.json")));
    }

    /// <summary>打开 .cs 时 file-based app 标记不能丢，否则保存时会多写一份 XML 头部。</summary>
    [Fact]
    public void OpeningFileBasedAppKeepsItsFlag()
    {
        var path = Path.Combine(_dir, "app.cs");
        File.WriteAllText(path, "#!/usr/bin/env dotnet\n#:property PublishAot=false\nConsole.WriteLine(1);\n");

        var opened = new QueryFileService(RecentPath).Open(path);

        Assert.True(opened.Document.IsFileBasedApp);
        Assert.False(opened.Document.HadHeader);
        Assert.Contains("#:property", opened.Document.Code, StringComparison.Ordinal);
    }

    private string CreateFile(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "// demo");
        return path;
    }
}
