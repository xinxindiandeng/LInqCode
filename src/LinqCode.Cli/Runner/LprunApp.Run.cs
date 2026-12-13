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
    // 主流程：解析参数 → 连接 → 恢复包 → 编译 → 执行 → 写结果 → 返回退出码。这是 lprun 的完整契约。
    public async Task<int> RunAsync(
        CliArgs args,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        var path = ResolveScriptPath(args.ScriptPath);
        if (path is null)
        {
            error.WriteLine($"找不到查询文件：{args.ScriptPath}");
            return ExitCodes.Usage;
        }

        QueryDocument document;
        try
        {
            document = QueryDocument.Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or QueryParseException)
        {
            error.WriteLine($"无法读取查询文件：{ex.Message}");
            return ExitCodes.Usage;
        }

        var declaredKind = QueryKindDetector.Detect(document);
        if (args.Language is { } language)
        {
            // Program 的入口是 Main(...)：切成语句/表达式后，带参数或带返回值的 Main 只会被当成
            // 普通方法声明（不会被展开成语句），编译通过但什么都不执行 —— 静默无输出比报错更难查。
            if (declaredKind is QueryKind.Program
                && language is not QueryKind.Program
                && WrapperGenerator.HasUninlinableMain(document.Code))
            {
                error.WriteLine(
                    $"脚本的 Program 入口 Main(...) 无法在 -lang={language} 下执行（带参数/返回值的方法体不能被展开成顶层语句）。"
                    + "请去掉 -lang 按 Program 运行，或把入口改写成无参 void Main。");
                return ExitCodes.Usage;
            }

            // 走 SetKind 而非直赋，避免 KindWasSpecified 误判为「脚本内未指定」而被重新推断覆盖。
            document.Header.SetKind(language);
        }

        // File-Based App 里暂时无法映射的指令不能静默吞掉，写到 stderr 让作者知道被忽略了。
        foreach (var warning in document.Warnings)
        {
            error.WriteLine($"警告：{warning}");
        }

        QueryConnection? connection = null;
        // -cx 显式指定优先；没给时退回脚本头部保存的连接 —— GUI 保存的 .linq 里带着 <Connection>，
        // 同一个脚本在命令行不该因为少了 -cx 就报「需要指定连接」。
        var explicitConnection = args.ConnectionName;
        var headerConnection = document.Header.Connection is { IsEmpty: false } header ? header : null;
        if (explicitConnection is not null || headerConnection is not null)
        {
            ConnectionInfo? connectionInfo;
            try
            {
                connectionInfo = explicitConnection is { } connectionName
                    ? FindConnection(connectionName)
                    : headerConnection is { } headerReference
                        ? FindConnection(headerReference)
                        : null;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                error.WriteLine($"无法读取连接配置：{ex.Message}");
                return ExitCodes.Usage;
            }

            if (connectionInfo is null)
            {
                var requested = explicitConnection ?? headerConnection?.DisplayName ?? headerConnection?.Id ?? "?";
                error.WriteLine(
                    $"找不到连接“{requested}”。请在应用中创建该连接，或检查 {_connectionsPath}。");
                return ExitCodes.Usage;
            }

            document.Header.Connection = new ConnectionHeader
            {
                Id = connectionInfo.Id == Guid.Empty ? null : connectionInfo.Id.ToString("D"),
                DisplayName = connectionInfo.Name,
            };

            try
            {
                connection = await ConnectionResolver
                    .ResolveAsync(connectionInfo, _secrets, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                error.WriteLine($"无法解析连接“{connectionInfo.Name}”：{ex.Message}");
                return ExitCodes.Usage;
            }
        }

        var queryDirectory = Path.GetDirectoryName(path)!;
        var kind = QueryKindDetector.Detect(document);

        var writer = new OutputWriter(output, error, args.Format, showInfo: !args.NoInfo);
        if (kind == QueryKind.Sql)
        {
            return await RunSqlAsync(document, connection, queryDirectory, writer, error, cancellationToken)
                .ConfigureAwait(false);
        }

        // 引用合成只此一处：Reference → GACReference（按简单名映射到 TPA）→ NuGet 还原结果。
        var references = HeaderReferences.Compose(document.Header).ToList();

        // 还原范围含正文里内联的 #r "nuget:…"：它们由 QueryDocument 统一并入生效引用。
        if (document.EffectiveNuGetReferences.Count > 0 && !await RestorePackagesAsync(args, document, references, error, cancellationToken)
                .ConfigureAwait(false))
        {
            return ExitCodes.Failure;
        }

        var compileOptions = new CompileOptions
        {
            QueryDirectory = queryDirectory,
            OutputDirectory = args.CompileOnly ? queryDirectory : null,
            AdditionalReferences = references,
            Optimize = args.Optimize,
            // -warn 要看编译期诊断：缓存命中的产物不带诊断，只能真编一次。
            Recompile = args.Recompile || args.Warn,
            EmitPdb = true,
        };

        CompileResult compileResult;
        try
        {
            compileResult = await _compiler.CompileAsync(document, compileOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
        catch (Exception ex)
        {
            writer.Complete();
            error.WriteLine($"编译失败：{ex.Message}");
            return ExitCodes.CompileError;
        }

        WriteDiagnostics(compileResult, args.Warn, error);

        if (!compileResult.IsSuccess || compileResult.Query is null)
        {
            // JSON 是流式数组，不收尾就会吐出半截文档（或空正文），机器消费方解析失败。
            writer.Complete();
            return ExitCodes.CompileError;
        }

        if (compileResult.MissingReferences.Count > 0 && !args.NoInfo)
        {
            error.WriteLine("缺少引用：" + string.Join(", ", compileResult.MissingReferences));
        }

        if (args.CompileOnly)
        {
            if (!args.NoInfo)
            {
                error.WriteLine($"编译成功：{compileResult.Query.AssemblyPath}");
            }

            writer.Complete();
            return ExitCodes.Success;
        }

        var executionOptions = new ExecutionOptions
        {
            UseProcessIsolation = false,
            WorkingDirectory = queryDirectory,
        };

        await using var session = _sessionFactory.Create(executionOptions);
        try
        {
            await session.StartAsync(cancellationToken).ConfigureAwait(false);
            var summary = await session
                .ExecuteAsync(
                    Guid.NewGuid().ToString("N")[..8],
                    compileResult.Query,
                    writer,
                    cancellationToken,
                    connection,
                    args.ScriptArgs)
                .ConfigureAwait(false);
            writer.Complete();
            return ExitCodes.From(summary.Status);
        }
        catch (OperationCanceledException)
        {
            writer.Complete();
            return ExitCodes.Cancelled;
        }
        catch (Exception ex)
        {
            writer.Complete();
            error.WriteLine($"运行时错误：{ex.Message}");
            return ExitCodes.RuntimeError;
        }
    }
}
