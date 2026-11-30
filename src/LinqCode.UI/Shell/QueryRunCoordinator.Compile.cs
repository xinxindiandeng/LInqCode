using System.IO;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

internal sealed partial class QueryRunCoordinator : IDisposable
{
    // 编译：NuGet 恢复 → 引用解析 → 编译 → 诊断上报。
    /// <summary>C# 管线的前半段：解析引用、编译、写诊断；返回 null 表示已经失败并写入结果区。</summary>
    private async Task<CompiledQuery?> CompileAsync(
        QueryTabViewModel tab,
        QueryDocument document,
        string queryDirectory,
        CancellationToken cancellationToken,
        string? entryPoint = null)
    {
        var references = await _references.ResolveAsync(tab, document, cancellationToken).ConfigureAwait(true);
        if (references is null)
        {
            return null;
        }

        _sink.ReportDirectiveWarnings(tab, document);

        var compileOptions = new CompileOptions
        {
            QueryDirectory = queryDirectory,
            AdditionalReferences = references.ToArray(),
            EmitPdb = true,
            Optimize = true,
            RuntimeVersion = document.Header.RuntimeVersion,
            EntryPoint = entryPoint,
        };

        var compileResult = await _services.Compiler.CompileAsync(document, compileOptions, cancellationToken)
            .ConfigureAwait(true);

        if (!compileResult.IsSuccess || compileResult.Query is null)
        {
            ResultChunkFactory.AddDiagnostics(tab, compileResult, _services.Localizer);
            _host.StatusText = _services.Localizer["Error.CompileFailed"];
            return null;
        }

        if (compileResult.MissingReferences.Count > 0)
        {
            tab.AddChunk(ResultChunkFactory.Text(
                tab,
                _services.Localizer.Format(
                    "Error.MissingReferences",
                    string.Join(", ", compileResult.MissingReferences))));
        }

        tab.SetCompiledQuery(compileResult.Query);
        return compileResult.Query;
    }
}