using System.Globalization;
using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Storage;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 原子写与路径安全判定的回归测试。这两块原来是 Runtime 的 internal 工具 +
/// 六份拷贝，下沉到 LinqCode.Abstractions 后由这里守「多进程不互相踩」与「不存在不抛」两条契约。
/// </summary>
public sealed class AtomicFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "linqcode-atomic-" + Guid.NewGuid().ToString("N"));

    public AtomicFileTests() => Directory.CreateDirectory(_dir);

    private string TargetPath => Path.Combine(_dir, "nested", "state.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void WriteCreatesDirectoryAndLeavesNoTemp()
    {
        AtomicFile.WriteAllText(TargetPath, "{\"v\":1}");

        Assert.Equal("{\"v\":1}", File.ReadAllText(TargetPath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(TargetPath)!, "*.tmp-*"));
    }

    [Fact]
    public async Task WriteAsyncCreatesDirectoryAndLeavesNoTemp()
    {
        await AtomicFile.WriteAllTextAsync(TargetPath, "{\"v\":2}");

        Assert.Equal("{\"v\":2}", File.ReadAllText(TargetPath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(TargetPath)!, "*.tmp-*"));
    }

    [Fact]
    public async Task ReadAllTextSurvivesConcurrentReplacement()
    {
        // 回归（架构审计 §5.2/§5.3）：File.ReadAllText 以 FileShare.Read 打开（不含 Delete），
        // 与 Move(overwrite: true) 需要的「目标可删除」互斥——读者持句柄时替换被拒，
        // 写者只能退避重试，读者也可能撞上 IOException。
        // AtomicFile.ReadAllText 放宽到 ReadWrite | Delete（与 NuGet.Client 的 FileSharePermissions 同口径），
        // 读者不再阻塞替换，且任何时刻读到的都是某个完整载荷。
        var payloads = Enumerable.Range(0, 8)
            .Select(index => new string((char)('a' + index), 2048 + index))
            .ToArray();

        AtomicFile.WriteAllText(TargetPath, payloads[0]);

        var problems = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var reads = 0;
        using var stop = new CancellationTokenSource();
        var reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (!payloads.Contains(AtomicFile.ReadAllText(TargetPath)))
                    {
                        problems.Enqueue("读到了半截或混拼的内容。");
                    }

                    Interlocked.Increment(ref reads);
                }
                catch (Exception ex)
                {
                    problems.Enqueue(ex.GetType().Name + ": " + ex.Message);
                }
            }
        });

        try
        {
            await Task.WhenAll(payloads.Select(payload =>
                Task.Run(() => AtomicFile.WriteAllTextAsync(TargetPath, payload))));
        }
        finally
        {
            await stop.CancelAsync();
            await reader;
        }

        Assert.Empty(problems.ToArray());
        Assert.True(reads > 0, "读者一次都没读到，测试没有覆盖到并发窗口。");
        Assert.Contains(File.ReadAllText(TargetPath), payloads);
    }

    [Fact]
    public void ReadAllTextKeepsBomDetectionAndMissingFileSemantics()
    {
        // 读辅助只是换了共享模式，语义必须与 File.ReadAllText 一致：
        // BOM 要吃掉、文件不存在要抛 FileNotFoundException（调用方按这个分支回退默认值）。
        var bomPath = Path.Combine(_dir, "bom.txt");
        File.WriteAllText(bomPath, "带BOM", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Assert.Equal("带BOM", AtomicFile.ReadAllText(bomPath));
        Assert.Throws<FileNotFoundException>(() => AtomicFile.ReadAllText(Path.Combine(_dir, "missing.txt")));
    }

    [Fact]
    public async Task ReadAllTextAsyncReadsUtf8AndThrowsWhenMissing()
    {
        await AtomicFile.WriteAllTextAsync(TargetPath, "内容");

        Assert.Equal("内容", await AtomicFile.ReadAllTextAsync(TargetPath));
        await Assert.ThrowsAsync<FileNotFoundException>(
            () => AtomicFile.ReadAllTextAsync(Path.Combine(_dir, "nope.json")));
    }

    [Fact]
    public void ReadAllTextAsyncDoesNotPostBackToCallerContext()
    {
        // 回归点（架构审计 §5.3 的编译坑）：本方法曾被写成 await using + 无处配置 ConfigureAwait，
        // 释放路径会把续体排回调用方同步上下文；服务层在 UI 线程调它，调用点再 .Result/.Wait() 就是死锁。
        // 探针上下文只做两件事：记一次投递、把回调转线程池（如果真排队到被阻塞的线程上，这里会 Join 超时）。
        AtomicFile.WriteAllText(TargetPath, new string('x', 256 * 1024));

        var posts = 0;
        string? text = null;
        var worker = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new PostCountingContext(() => Interlocked.Increment(ref posts)));
            text = AtomicFile.ReadAllTextAsync(TargetPath).GetAwaiter().GetResult();
        })
        {
            IsBackground = true,
        };

        worker.Start();

        Assert.True(worker.Join(TimeSpan.FromSeconds(30)), "读方法在单线程上下文里没有返回，疑似捕获了同步上下文。");
        Assert.Equal(256 * 1024, text!.Length);
        Assert.Equal(0, posts);
    }

    /// <summary>只记投递次数、不真正串行化：投递即视为「捕获了上下文」，但要让等待方还能完成。</summary>
    private sealed class PostCountingContext(Action onPost) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            onPost();
            ThreadPool.QueueUserWorkItem(_ => callback(state));
        }
    }

    [Fact]
    public async Task ConcurrentWritersNeverProduceTornFile()
    {
        // 回归点：以前四个 Store 各自用固定 ".tmp" 名，多进程/多任务同时写会互相覆盖，
        // 读到的是别的写者的半截内容甚至空文件。GUID 临时名保证「最后一个 Move 胜出」且内容完整。
        var payloads = Enumerable.Range(0, 20)
            .Select(index => new string((char)('a' + (index % 26)), 4096 + index))
            .ToArray();

        var writers = payloads.Select(payload => Task.Run(() =>
            AtomicFile.WriteAllTextAsync(TargetPath, payload))).ToArray();

        // 写的同时持续读：任何一次读到的都必须是某个完整载荷，不允许出现空或混拼。
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (writers.Any(writer => !writer.IsCompleted) && DateTime.UtcNow < deadline)
        {
            if (File.Exists(TargetPath))
            {
                try
                {
                    var seen = File.ReadAllText(TargetPath);
                    Assert.True(payloads.Contains(seen), "读到了半截或混拼的内容。");
                }
                catch (IOException)
                {
                    // 读与替换撞车：真实读者也会遇到，跳过这一次采样即可。
                }
            }

            // 读也参与抢锁：不加间隔会让 Move 长时间撞上共享冲突，测试变成在测重试次数。
            Thread.Sleep(5);
        }

        await Task.WhenAll(writers);
        Assert.True(payloads.Contains(File.ReadAllText(TargetPath)), "最终内容不是任何一个完整载荷。");
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(TargetPath)!, "*.tmp-*"));
    }

    [Fact]
    public void BackupReturnsFalseWhenSourceMissing()
    {
        // 损坏备份是启动路径上的尽力而为：源文件不存在时必须安静返回 false，不能抛。
        Assert.False(AtomicFile.Backup(Path.Combine(_dir, "missing.json"), "corrupt"));
    }

    [Fact]
    public void BackupRenamesWithReason()
    {
        AtomicFile.WriteAllText(TargetPath, "{}");

        Assert.True(AtomicFile.Backup(TargetPath, "corrupt"));
        Assert.False(File.Exists(TargetPath));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(TargetPath)!, "state.json.bad-*-corrupt"));
    }

    [Fact]
    public void IsReparsePointIsFalseForMissingPath()
    {
        // 回归点：六份拷贝里三份漏了存在性判断，对不存在的路径 File.GetAttributes 会抛
        // FileNotFoundException，而调用点普遍写成 if (IsReparsePoint(p)) throw。
        Assert.False(PathSafety.IsReparsePoint(Path.Combine(_dir, "nope.txt")));
        Assert.False(PathSafety.IsReparsePoint(Path.Combine(_dir, "nope-dir", "nope.txt")));
    }

    [Fact]
    public void IsReparsePointIsFalseForRegularFile()
    {
        AtomicFile.WriteAllText(TargetPath, "{}");

        Assert.False(PathSafety.IsReparsePoint(TargetPath));
    }

    /// <summary>
    /// 压测（对照）：只有写者、没有读者。同路径写者被桶锁串行化，理论上不该有任何失败。
    /// 这一条与下一条配对使用：它绿而下一条红，就说明干扰源是读者而不是写者之间的竞争。
    /// </summary>
    [Fact]
    public async Task ConcurrentWritersWithoutReadersDoNotThrow()
    {
        const int writerCount = 8;
        const int writesPerWriter = 12;
        const int payloadSize = 4096;
        AtomicFile.WriteAllText(TargetPath, new string('0', payloadSize));

        var failures = new List<Exception>();
        var writerTasks = Enumerable.Range(0, writerCount).Select(writer => Task.Run(async () =>
        {
            var payload = new string((char)('a' + writer), payloadSize);
            for (var i = 0; i < writesPerWriter; i++)
            {
                try
                {
                    if ((i & 1) == 0)
                    {
                        AtomicFile.WriteAllText(TargetPath, payload);
                    }
                    else
                    {
                        await AtomicFile.WriteAllTextAsync(TargetPath, payload);
                    }
                }
                catch (Exception ex)
                {
                    lock (failures)
                    {
                        failures.Add(ex);
                    }
                }
            }
        })).ToArray();

        await Task.WhenAll(writerTasks);

        Assert.Empty(failures);
    }

    /// <summary>
    /// 压测：多写者与多读者同时跑。读者读到的任何内容都必须是**某一次完整写入**，
    /// 不能是两段拼接的半截内容 —— 原子替换一旦退化成「直接写目标」，这里立刻抓到。
    /// </summary>
    /// <remarks>
    /// 用「整串同一字符」当不变量：不同写者用不同字符，读到夹花就说明读者看见了中间态。
    /// 同步版与异步版交替写，是因为这两条路径的锁范围不同（同步版整段持锁、异步版只锁 Move）。
    /// </remarks>
    [Fact]
    public async Task ConcurrentWritersAndReadersNeverSeeTornContent()
    {
        const int writerCount = 8;
        const int writesPerWriter = 12;
        const int readerCount = 4;
        const int payloadSize = 4096;
        AtomicFile.WriteAllText(TargetPath, new string('0', payloadSize));

        using var stop = new CancellationTokenSource();
        var torn = new List<string>();
        var readFailures = new List<Exception>();

        var readerTasks = Enumerable.Range(0, readerCount).Select(_ => Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var text = AtomicFile.ReadAllText(TargetPath);
                    if (text.Length != payloadSize || text.Any(character => character != text[0]))
                    {
                        lock (torn)
                        {
                            torn.Add(text.Length + ":" + text[..Math.Min(16, text.Length)]);
                        }
                    }
                }
                catch (FileNotFoundException)
                {
                    // 替换瞬间理论上不该出现，真出现也不影响不变量判定。
                }
                catch (Exception ex)
                {
                    lock (readFailures)
                    {
                        readFailures.Add(ex);
                    }
                }
            }
        })).ToArray();

        var writerTasks = Enumerable.Range(0, writerCount).Select(writer => Task.Run(async () =>
        {
            var payload = new string((char)('a' + writer), payloadSize);
            for (var i = 0; i < writesPerWriter; i++)
            {
                if ((i & 1) == 0)
                {
                    AtomicFile.WriteAllText(TargetPath, payload);
                }
                else
                {
                    await AtomicFile.WriteAllTextAsync(TargetPath, payload);
                }
            }
        })).ToArray();

        await Task.WhenAll(writerTasks);
        stop.Cancel();
        await Task.WhenAll(readerTasks);

        Assert.Empty(torn);
        Assert.Empty(readFailures);
        var final = AtomicFile.ReadAllText(TargetPath);
        Assert.Equal(payloadSize, final.Length);
        Assert.Single(final.Distinct());
    }

    /// <summary>
    /// 压测：并发改模块禁用集合，重新打开后一条都不能丢。
    /// <see cref="ModuleStateStore"/> 在锁内落盘，掉一条就是锁或落盘口径出了问题。
    /// </summary>
    [Fact]
    public void ConcurrentModuleStateUpdatesAreNotLost()
    {
        var stateRoot = Path.Combine(_dir, "state-root");
        Directory.CreateDirectory(stateRoot);
        var store = new ModuleStateStore(stateRoot);
        var ids = Enumerable.Range(0, 32)
            .Select(index => "module-" + index.ToString("D2", CultureInfo.InvariantCulture))
            .ToArray();

        Parallel.ForEach(ids, id => store.SetDisabled(id, disabled: true));

        var reopened = new ModuleStateStore(stateRoot);
        Assert.All(ids, id => Assert.True(reopened.IsDisabled(id), "丢了禁用项：" + id));
    }
}
