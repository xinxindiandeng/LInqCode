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

public sealed class RoslynQueryCompiler : IQueryCompiler
{
    private readonly ILogger<RoslynQueryCompiler> _logger;
    private readonly string _cacheRoot;
    private readonly Lazy<IReadOnlyList<MetadataReference>> _platformReferences;

    public RoslynQueryCompiler(ILogger<RoslynQueryCompiler>? logger = null, string? cacheRoot = null)
    {
        _logger = logger ?? NullLogger<RoslynQueryCompiler>.Instance;
        _cacheRoot = cacheRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinqCode", "Cache", "compile");
        _platformReferences = new Lazy<IReadOnlyList<MetadataReference>>(CreatePlatformReferences);
        _ = Task.Run(PruneCache);
    }

    private void PruneCache()
    {
        try
        {
            var deleted = CompileCachePruner.Prune(_cacheRoot);
            if (deleted > 0)
            {
                _logger.LogInformation("清理编译缓存 {Count} 项", deleted);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "编译缓存清理失败");
        }
    }

    public Task<CompileResult> CompileAsync(
        QueryDocument document,
        CompileOptions options,
        CancellationToken cancellationToken) =>
        Task.Run(() => Compile(document, options, cancellationToken), cancellationToken);

    private CompileResult Compile(QueryDocument document, CompileOptions options, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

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

    private static (EmitResult Result, MemoryStream Dll, MemoryStream? Pdb) CompileGenerated(
        GeneratedQuery generated,
        IReadOnlyList<MetadataReference> references,
        CompileOptions options,
        LanguageVersion languageVersion,
        string assemblyName,
        string sourcePath,
        CancellationToken cancellationToken)
    {
        var parseOptions = new CSharpParseOptions(
            languageVersion,
            kind: generated.IsScript ? SourceCodeKind.Script : SourceCodeKind.Regular,
            preprocessorSymbols: options.Defines);
        var syntaxTree = CSharpSyntaxTree.ParseText(
            generated.Source,
            parseOptions,
            path: sourcePath,
            encoding: Encoding.UTF8,
            cancellationToken: cancellationToken);

        var compilationOptions = new CSharpCompilationOptions(
            generated.IsProgram || generated.IsScript ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
            scriptClassName: generated.IsScript ? ScriptQueryGenerator.ScriptClassName : null,
            optimizationLevel: options.Optimize ? OptimizationLevel.Release : OptimizationLevel.Debug,
            nullableContextOptions: NullableContextOptions.Enable,
            deterministic: true,
            allowUnsafe: true,
            concurrentBuild: true);

        var compilation = CSharpCompilation.Create(assemblyName, new[] { syntaxTree }, references, compilationOptions);

        var dllStream = new MemoryStream();
        var pdbStream = options.EmitPdb ? new MemoryStream() : null;
        // 调试目录必须记录实际落盘的 PDB 名称，否则 netcoredbg 找不到符号、断点无法绑定。
        var emitOptions = new EmitOptions(
            debugInformationFormat: DebugInformationFormat.PortablePdb,
            pdbFilePath: "query.pdb");

        var emitResult = compilation.Emit(
            dllStream,
            pdbStream,
            options: emitOptions,
            cancellationToken: cancellationToken);

        return (emitResult, dllStream, pdbStream);
    }

    private IReadOnlyList<MetadataReference> BuildReferences(CompileOptions options, out IReadOnlyList<string> missing)
    {
        // 查询指定了本机已安装的 .NET 版本时，用该版本的引用程序集编译；没有对应包则回退到宿主运行时。
        var runtimeReferences = RuntimeReferencePacks.TryLoad(options.RuntimeVersion);
        var extra = ReferenceResolver.Resolve(options, out missing, includePlatformReferences: runtimeReferences is null);
        var platform = runtimeReferences ?? _platformReferences.Value;
        var result = new List<MetadataReference>(platform.Count + extra.Count);
        result.AddRange(platform);
        result.AddRange(extra);
        return result;
    }

    private static IReadOnlyList<string> ResolveRuntimeReferencePaths(CompileOptions options)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        foreach (var reference in options.AdditionalReferences)
        {
            var path = ReferenceResolver.ResolveReferencePath(reference, options.QueryDirectory);
            if (File.Exists(path) && IsManagedAssemblyPath(path) && seen.Add(path))
            {
                paths.Add(path);
            }
        }

        return paths;
    }

    private static bool IsManagedAssemblyPath(string path) =>
        string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> BuildMissingOptions(CompileOptions options)
    {
        if (options.AdditionalReferences.Count == 0)
        {
            return Array.Empty<string>();
        }

        // 判定必须与真正解析时同口径：`<Reference>libs/foo.dll</Reference>` 是相对查询目录的，
        // 直接 File.Exists 会把它当成「缺失」而误报。占位符（<%…%>）不是路径，直接跳过。
        return options.AdditionalReferences
            .Where(reference => !reference.StartsWith('<'))
            .Where(reference => !File.Exists(ReferenceResolver.ResolveReferencePath(reference, options.QueryDirectory)))
            .ToArray();
    }

    private static IReadOnlyList<MetadataReference> CreatePlatformReferences()
    {
        var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        if (string.IsNullOrEmpty(tpa))
        {
            return Array.Empty<MetadataReference>();
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var references = new List<MetadataReference>();
        foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!seen.Add(Path.GetFileName(path)))
            {
                continue;
            }

            // 无 deps.json 时 TPA 会包含程序目录下的原生库，Roslyn 只接受带元数据的程序集。
            if (!MetadataReferenceCache.IsManagedAssembly(path))
            {
                continue;
            }

            try
            {
                references.Add(MetadataReferenceCache.Create(path));
            }
            catch (IOException)
            {
                // 跳过暂不可读的运行时程序集
            }
            catch (BadImageFormatException)
            {
                // 原生库
            }
        }

        return references;
    }

    private static string NormalizeSourcePath(string? sourcePath) =>
        string.IsNullOrWhiteSpace(sourcePath) ? "query.linq" : sourcePath.Replace('\\', '/');

    private static string ComputeHash(
        QueryDocument document,
        CompileOptions options,
        GeneratedQuery generated,
        string sourcePath)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(sha, generated.IsScript ? "script" : "wrapper");
        Append(sha, generated.Source);
        Append(sha, document.ToFileText());
        Append(sha, string.Join("\n", options.Defines));
        Append(sha, string.Join("\n", options.AdditionalReferences));
        Append(sha, options.Optimize ? "release" : "debug");
        // 不同 .NET 版本的引用程序集会产生不同的编译结果，必须计入缓存键。
        Append(sha, options.RuntimeVersion ?? "auto");
        Append(sha, sourcePath);
        Append(sha, typeof(RoslynQueryCompiler).Assembly.GetName().Version?.ToString() ?? "0");
        foreach (var path in Directory.EnumerateFiles(AppContext.BaseDirectory, "LinqCode.Runtime.dll"))
        {
            Append(sha, File.GetLastWriteTimeUtc(path).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset().AsSpan(0, 8));
    }

    private static void Append(IncrementalHash hash, string value) =>
        hash.AppendData(Encoding.UTF8.GetBytes(value));

    private static void WriteAtomic(string path, MemoryStream content)
    {
        // 临时名带随机后缀：同一份查询在两个窗口/进程同时编译时，固定 ".tmp" 会让
        // 后到的那次撞上 FileShare.None 抛 IOException（AtomicFile 就是 Guid 后缀的做法）。
        var tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                content.Position = 0;
                content.CopyTo(file);
                file.Flush(flushToDisk: true);
            }

            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp))
            {
                try
                {
                    File.Delete(tmp);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 清理失败不影响编译结果：下次同键还会命中已有产物。
                }
            }
        }
    }
}
