using System.Text;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Execution;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 回归：查询体在带 UI 同步上下文的线程上起跑时，用户代码里的 await 会把续延
/// 捕获回 UI 线程；查询入口同步等待续延（Roslyn 脚本入口的行为）时构成死锁，
/// 示例 03-async 在 Arc 里冻住界面就是这条链。修复约定见 QueryExecutor.RunAsync。
/// </summary>
public class QueryExecutorSyncContextTests
{
    /// <summary>Post 进来的续延永不执行——模拟被卡死的 UI 线程消息泵。</summary>
    private sealed class NeverPumpingContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            // 故意不执行：任何依赖这个上下文才能继续的 Task 都永远完不成。
        }
    }

    [Fact]
    public void QueryWithAwaitDoesNotDeadlockOnUiSyncContext()
    {
        var assemblyPath = Path.Combine(Path.GetTempPath(), $"lp-sync-ctx-probe-{Guid.NewGuid():N}.dll");
        try
        {
            CompileQueryAssembly(assemblyPath);

            // 必须用独立线程承载「UI 线程」：xUnit 的测试线程装着它自己的异步上下文，
            // 在这里换上永不泵消息的桩会让测试自身的 await 也失去续延（宿主偶发挂死的源头）。
            // 独立线程同步等待查询，超时即失败而不是把宿主挂死；线程退出后桩上下文随之消失。
            QueryRunResult? result = null;
            Exception? failure = null;
            var worker = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new NeverPumpingContext());
                try
                {
                    result = QueryExecutor.RunAsync(
                            BuildQuery(assemblyPath, "sync-ctx-probe"),
                            "sync-ctx-test",
                            _ => { },
                            new FormatOptions(),
                            CancellationToken.None)
                        .GetAwaiter()
                        .GetResult();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            })
            {
                IsBackground = true,
            };

            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(10)),
                "查询在带 UI 同步上下文的线程上起跑后死锁：await 续延被捕获回永不泵消息的上下文。");
            Assert.Null(failure);
            Assert.Equal(QueryStatus.Completed, result!.Summary.Status);
        }
        finally
        {
            // ALC 的卸载是异步的，DLL 可能还被短暂锁定；删不掉就留给系统临时目录清理。
            try { File.Delete(assemblyPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static CompiledQuery BuildQuery(string assemblyPath, string sourceHash) =>
        new(
            SourceHash: sourceHash,
            AssemblyPath: assemblyPath,
            PdbPath: null,
            EntryTypeName: null,
            EntryMethodName: null,
            IsProgram: true,
            AutoDumpResult: false,
            Diagnostics: Array.Empty<DiagnosticInfo>());

    /// <summary>编一个最小的查询程序集：入口含真实 await，续延默认捕获调用线程的同步上下文。</summary>
    private static void CompileQueryAssembly(string outputPath)
    {
        const string code = """
            using System.Threading.Tasks;
            internal static class Program
            {
                private static async Task<int> Main()
                {
                    await Task.Delay(50);
                    return 42;
                }
            }
            """;

        var compilation = CSharpCompilation.Create(
            "sync-ctx-probe",
            [CSharpSyntaxTree.ParseText(code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.ConsoleApplication));

        using var peStream = new MemoryStream();
        var result = compilation.Emit(peStream);
        Assert.True(
            result.Success,
            "探针程序集编译失败：" + string.Join("; ", result.Diagnostics
                .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)));
        File.WriteAllBytes(outputPath, peStream.ToArray());
    }
}
