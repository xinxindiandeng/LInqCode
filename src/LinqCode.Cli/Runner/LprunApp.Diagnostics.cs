using System.Text.Json;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.NuGet;
using LinqCode.Cli.ArgParsing;
using LinqCode.Cli.Output;
using LinqCode.Core.Queries;
using LinqCode.Drivers.EFCore;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Connections;
using LinqCode.Runtime.Execution;
using LinqCode.Runtime.NuGet;

namespace LinqCode.Cli.Runner;

public sealed partial class LprunApp : IDisposable
{
    // 诊断输出：编译错误按行列翻译成编辑器可点的格式。
    private static void WriteDiagnostics(CompileResult result, bool includeWarnings, TextWriter error)
    {
        foreach (var diagnostic in result.Diagnostics)
        {
            if (diagnostic.IsError)
            {
                error.WriteLine($"{diagnostic.Id} ({diagnostic.StartLine},{diagnostic.StartColumn}): {diagnostic.Message}");
            }
            else if (includeWarnings)
            {
                error.WriteLine(
                    $"warning {diagnostic.Id} ({diagnostic.StartLine},{diagnostic.StartColumn}): {diagnostic.Message}");
            }
        }

        if (!result.IsSuccess && result.MissingReferences.Count > 0)
        {
            error.WriteLine("缺少引用：" + string.Join(", ", result.MissingReferences));
        }
    }
}
