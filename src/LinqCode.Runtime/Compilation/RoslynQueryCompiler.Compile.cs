using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Runtime.Compilation;

public sealed partial class RoslynQueryCompiler : IQueryCompiler
{
    // 编译主流程：先按脚本形态编，失败再按「plan」形态重编；两条重试判据（脚本不兼容 / params span）必须与主流程同片。
    private CompileResult Compile(QueryDocument document, CompileOptions options, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        // 子脚本加载尚未实现（docs/示例库兼容性报告.md 已列明）：提前给一条明确诊断。
        // 不提前拦的话这里会退回包装器按 Regular 解析，Roslyn 只会报 CS8097
        // 「只允许在脚本中使用 #load」，把「没实现」伪装成「用错模式」。
        if (TryFindLoadDirective(document.Code, out var loadLine))
        {
            return new CompileResult(
                false,
                null,
                new[]
                {
                    new DiagnosticInfo(
                        "RT.LOAD_UNSUPPORTED",
                        Abstractions.Execution.DiagnosticSeverity.Error,
                        "子脚本加载（#load）尚未实现，请把被加载文件的内容合并进当前脚本。",
                        loadLine,
                        1,
                        loadLine,
                        1),
                },
                Array.Empty<string>(),
                stopwatch.Elapsed,
                false);
        }

        // 内联 #r 只实现了 nuget 形式：其余写法直接交给 Roslyn 会得到 CS7011「仅脚本中允许使用 #r」，
        // 把「没实现」伪装成「用错模式」（与 #load 同一类问题）。
        if (NuGetInlineDirectives.TryFindUnsupported(document.Code, out var referenceLine))
        {
            return new CompileResult(
                false,
                null,
                new[]
                {
                    new DiagnosticInfo(
                        "RT.REFERENCE_UNSUPPORTED",
                        Abstractions.Execution.DiagnosticSeverity.Error,
                        "内联 #r 只支持 nuget 形式（#r \"nuget:包名, 版本\"）；本地程序集请写在查询头部的 <Reference> 里。",
                        referenceLine,
                        1,
                        referenceLine,
                        1),
                },
                Array.Empty<string>(),
                stopwatch.Elapsed,
                false);
        }

        // My Extensions：把扩展库产物与它声明的命名空间并进本次编译。
        // 单一注入点意味着 WPF / Arc / CLI / 调试共用同一条链路，没有「哪个前端忘了加」的分叉。
        if (!MyExtensionsLibrary.IsCompilingSelf
            && !document.Header.DisableMyExtensions
            && MyExtensionsLibrary.TryGetCompiledAssembly(out var extensionAssembly, out var extensionNamespaces))
        {
            options = options with
            {
                AdditionalReferences = [.. options.AdditionalReferences, extensionAssembly],
            };

            if (extensionNamespaces.Count > 0)
            {
                var header = document.Header.Clone();
                foreach (var ns in extensionNamespaces)
                {
                    if (!header.Namespaces.Contains(ns))
                    {
                        header.Namespaces.Add(ns);
                    }
                }

                document = document.WithHeader(header);
            }
        }

        var sourcePath = NormalizeSourcePath(options.SourcePath);
        var firstLine = WrapperGenerator.FindFirstExecutableLine(document.Code);

        // 脚本编译能直接覆盖 LINQPad 的顶层变量/方法语义；namespace、扩展方法、file 类型
        // 和 ref struct 字段不在脚本类允许的形态内，回退到旧包装器。
        if (ScriptQueryGenerator.TryGenerate(document, sourcePath, out var script, options.EntryPoint))
        {
            var scriptResult = TryCompilePlan(
                document, options, sourcePath, firstLine, script, stopwatch, cancellationToken, out var incompatible);
            if (!incompatible)
            {
                // 表达式模式把整段包成 ScriptDump.WriteAsync(expr)；expr 返回 void（Util.RawHtml 之类）
                // 时会报 CS1503。改成语句形态（不自动输出）再编一次，只在失败路径多编一遍。
                if (scriptResult is { IsSuccess: false }
                    && scriptResult.Diagnostics.Any(diagnostic => diagnostic.Id == "CS1503")
                    && ScriptQueryGenerator.TryGenerate(
                        document, sourcePath, out var statementScript, options.EntryPoint, forceStatement: true))
                {
                    var retry = TryCompilePlan(
                        document, options, sourcePath, firstLine, statementScript, stopwatch, cancellationToken, out var retryIncompatible);
                    if (!retryIncompatible && retry is { IsSuccess: true })
                    {
                        return retry;
                    }
                }

                return scriptResult!;
            }

            _logger.LogDebug("脚本编译不适用，回退包装器");
        }

        GeneratedQuery generated;
        try
        {
            generated = WrapperGenerator.Generate(document, sourcePath, options.EntryPoint);
        }
        catch (NotSupportedException ex)
        {
            return new CompileResult(
                false,
                null,
                new[]
                {
                    new DiagnosticInfo("RT.UNSUPPORTED", Abstractions.Execution.DiagnosticSeverity.Error, ex.Message, 1, 1, 1, 1),
                },
                Array.Empty<string>(),
                stopwatch.Elapsed,
                false);
        }

        return TryCompilePlan(
            document, options, sourcePath, firstLine, generated, stopwatch, cancellationToken, out _)!;
    }

    private CompileResult? TryCompilePlan(
        QueryDocument document,
        CompileOptions options,
        string sourcePath,
        int firstLine,
        GeneratedQuery generated,
        Stopwatch stopwatch,
        CancellationToken cancellationToken,
        out bool incompatible)
    {
        incompatible = false;
        var hash = ComputeHash(document, options, generated, sourcePath);
        var outputDirectory = options.OutputDirectory ?? Path.Combine(_cacheRoot, hash);
        var assemblyPath = Path.Combine(outputDirectory, "query.dll");
        var pdbPath = Path.Combine(outputDirectory, "query.pdb");
        var missing = BuildMissingOptions(options);
        var runtimeReferencePaths = ResolveRuntimeReferencePaths(options);

        if (!options.Recompile && File.Exists(assemblyPath))
        {
            _logger.LogDebug("编译缓存命中 {Hash}", hash);
            return new CompileResult(
                true,
                new CompiledQuery(hash, assemblyPath, File.Exists(pdbPath) ? pdbPath : null,
                    generated.EntryTypeName, generated.EntryMethodName, generated.IsProgram, generated.AutoDumpResult,
                    Array.Empty<DiagnosticInfo>())
                {
                    FirstExecutableLine = firstLine,
                    RuntimeReferencePaths = runtimeReferencePaths,
                },
                Array.Empty<DiagnosticInfo>(),
                missing,
                stopwatch.Elapsed,
                true);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var references = BuildReferences(options, out var missingReferences);
        var assemblyName = "LpQuery_" + hash;
        // Preview：让 LINQPad 示例库里的 C# 14 预览特性（field 关键字、扩展成员、
        // 空条件赋值等）也能直接运行；稳定特性是它的子集，不影响普通脚本。
        var (emitResult, dllStream, pdbStream) = CompileGenerated(
            generated, references, options, LanguageVersion.Preview, assemblyName, sourcePath, cancellationToken);
        try
        {
            var diagnostics = MapDiagnostics(emitResult);
            if (!emitResult.Success && NeedsParamsSpanRetry(emitResult.Diagnostics))
            {
                // .NET 10 BCL 的部分 params ReadOnlySpan 重载在表达式树中非法（CS8640/CS9226）；
                // C# 12 不展开这类重载，回退后同一脚本可正常执行。
                _logger.LogDebug("表达式树与 params-span 重载冲突，回退 C# 12 重试");
                dllStream.Dispose();
                pdbStream?.Dispose();
                (emitResult, dllStream, pdbStream) = CompileGenerated(
                    generated, references, options, LanguageVersion.CSharp12, assemblyName, sourcePath, cancellationToken);
                if (emitResult.Success)
                {
                    diagnostics = MapDiagnostics(emitResult);
                }
            }

            if (!emitResult.Success)
            {
                if (generated.IsScript && IsScriptIncompatible(emitResult.Diagnostics))
                {
                    incompatible = true;
                    return null;
                }

                _logger.LogInformation("编译失败，{Count} 条诊断", diagnostics.Length);
                return new CompileResult(false, null, diagnostics, missingReferences, stopwatch.Elapsed, false);
            }

            Directory.CreateDirectory(outputDirectory);
            WriteAtomic(assemblyPath, dllStream);
            if (pdbStream is not null)
            {
                WriteAtomic(pdbPath, pdbStream);
            }

            _logger.LogInformation("编译成功 {Hash} 耗时 {ElapsedMs:F0} ms", hash, stopwatch.Elapsed.TotalMilliseconds);

            return new CompileResult(
                true,
                new CompiledQuery(
                    hash,
                    assemblyPath,
                    pdbStream is null ? null : pdbPath,
                    generated.EntryTypeName,
                    generated.EntryMethodName,
                    generated.IsProgram,
                    generated.AutoDumpResult,
                    diagnostics)
                {
                    FirstExecutableLine = firstLine,
                    RuntimeReferencePaths = runtimeReferencePaths,
                },
                diagnostics,
                missingReferences,
                stopwatch.Elapsed,
                false);
        }
        finally
        {
            dllStream.Dispose();
            pdbStream?.Dispose();
        }
    }

    private static bool TryFindLoadDirective(string code, out int line)
    {
        var lines = code.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (lines[index].TrimStart().StartsWith("#load ", StringComparison.Ordinal))
            {
                line = index + 1;
                return true;
            }
        }

        line = 1;
        return false;
    }

    private static bool IsScriptIncompatible(IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.Any(d => d.Id is "CS8345" or "CS9054" or "CS1109" or "CS7021"
            or "CS7099" or "CS0542" or "CS5001" or "CS0236" or "CS0120" or "CS8803");

    private static bool NeedsParamsSpanRetry(IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.Any(d => d.Id is "CS8640" or "CS9226");

    private static DiagnosticInfo[] MapDiagnostics(EmitResult result) =>
        result.Diagnostics
            .Where(d => d.Severity != Microsoft.CodeAnalysis.DiagnosticSeverity.Hidden)
            .Select(DiagnosticMapper.Map)
            .ToArray();
}
