using System.Text.Json;
using Lp.Abstractions.Connections;
using Lp.Abstractions.Execution;
using Lp.Abstractions.NuGet;
using Lp.Cli.ArgParsing;
using Lp.Cli.Output;
using Lp.Core.Queries;
using Lp.Drivers.EFCore;
using Lp.Runtime.Compilation;
using Lp.Runtime.Connections;
using Lp.Runtime.Execution;
using Lp.Runtime.NuGet;

namespace Lp.Cli.Runner;

/// <summary>lprun 主流程：读脚本 → 应用覆盖项 → 编译 → 执行 → 输出。</summary>
public sealed class LprunApp : IDisposable
{
    private static readonly JsonSerializerOptions ConnectionJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly IQueryCompiler _compiler;
    private readonly IQuerySessionFactory _sessionFactory;
    private readonly IPackageRestorer? _packageRestorer;
    private readonly string _connectionsPath;
    private readonly bool _ownsPackageRestorer;
    private readonly ISecretStore? _secrets;

    public LprunApp(
        IQueryCompiler compiler,
        IQuerySessionFactory sessionFactory,
        IPackageRestorer? packageRestorer = null,
        string? connectionsPath = null,
        bool ownsPackageRestorer = false,
        ISecretStore? secrets = null)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(sessionFactory);
        _compiler = compiler;
        _sessionFactory = sessionFactory;
        _packageRestorer = packageRestorer;
        _connectionsPath = connectionsPath ?? DefaultConnectionsPath;
        _ownsPackageRestorer = ownsPackageRestorer;
        _secrets = secrets;
    }

    public static string DefaultConnectionsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lp", "connections.json");

    public static LprunApp CreateDefault()
    {
        var restorer = new NuGetRestorer(new NuGetCache(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lp", "nuget")));
        return new LprunApp(
            new RoslynQueryCompiler(),
            new QuerySessionFactory(connectionFactory: EfCoreDrivers.CreateConnectionFactory()),
            restorer,
            ownsPackageRestorer: true);
    }

    public void Dispose()
    {
        if (_ownsPackageRestorer)
        {
            (_packageRestorer as IDisposable)?.Dispose();
        }
    }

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

        if (args.Language is { } language)
        {
            // 走 SetKind 而非直赋，避免 KindWasSpecified 误判为「脚本内未指定」而被重新推断覆盖。
            document.Header.SetKind(language);
        }

        // File-Based App 里暂时无法映射的指令不能静默吞掉，写到 stderr 让作者知道被忽略了。
        foreach (var warning in document.Warnings)
        {
            error.WriteLine($"警告：{warning}");
        }

        QueryConnection? connection = null;
        if (args.ConnectionName is { } connectionName)
        {
            ConnectionInfo? connectionInfo;
            try
            {
                connectionInfo = FindConnection(connectionName);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                error.WriteLine($"无法读取连接配置：{ex.Message}");
                return ExitCodes.Usage;
            }

            if (connectionInfo is null)
            {
                error.WriteLine(
                    $"找不到连接“{connectionName}”。请在应用中创建该连接，或检查 {_connectionsPath}。");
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
                error.WriteLine($"无法解析连接“{connectionName}”：{ex.Message}");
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

        var references = document.Header.References.ToList();
        AddGacReferences(document, references);

        if (document.Header.NuGetReferences.Count > 0 && !await RestorePackagesAsync(args, document, references, error, cancellationToken)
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
            Recompile = args.Recompile,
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
            error.WriteLine($"编译失败：{ex.Message}");
            return ExitCodes.CompileError;
        }

        WriteDiagnostics(compileResult, args.Warn, error);

        if (!compileResult.IsSuccess || compileResult.Query is null)
        {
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
                    connection)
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

    private async Task<int> RunSqlAsync(
        QueryDocument document,
        QueryConnection? connection,
        string queryDirectory,
        OutputWriter writer,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        if (connection is null)
        {
            error.WriteLine("SQL 查询需要通过 -cx 指定连接。");
            return ExitCodes.Usage;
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
                .ExecuteSqlAsync(
                    Guid.NewGuid().ToString("N")[..8],
                    document.Code,
                    connection,
                    writer,
                    cancellationToken)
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

    private async Task<bool> RestorePackagesAsync(
        CliArgs args,
        QueryDocument document,
        List<string> references,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        if (_packageRestorer is null)
        {
            error.WriteLine("未启用 NuGet 还原，无法解析 <NuGetReference>。");
            return false;
        }

        var packages = document.Header.NuGetReferences
            .Select(reference => new PackageRef(
                reference.Id,
                args.RefreshNuGet ? string.Empty : reference.Version ?? string.Empty))
            .ToArray();

        try
        {
            var restored = await _packageRestorer.RestoreAsync(packages, cancellationToken).ConfigureAwait(false);
            references.AddRange(restored);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            error.WriteLine($"NuGet 还原失败：{ex.Message}");
            return false;
        }
    }

    private const long MaxConnectionsFileBytes = 8L * 1024 * 1024;

    private ConnectionInfo? FindConnection(string name)
    {
        if (!File.Exists(_connectionsPath))
        {
            return null;
        }

        // 预检大小，避免畸形/超大 connections.json 一次性读入内存；超限按「找不到连接」处理。
        FileInfo fileInfo;
        try
        {
            fileInfo = new FileInfo(_connectionsPath);
            if (fileInfo.Length > MaxConnectionsFileBytes)
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var file = JsonSerializer.Deserialize<ConnectionFileDto>(
            File.ReadAllText(_connectionsPath),
            ConnectionJsonOptions);

        return file?.Connections?
            .FirstOrDefault(connection =>
                string.Equals(connection.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static void AddGacReferences(QueryDocument document, List<string> references)
    {
        if (document.Header.GacReferences.Count == 0)
        {
            return;
        }

        var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        if (string.IsNullOrEmpty(tpa))
        {
            return;
        }

        var platformAssemblies = tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var reference in document.Header.GacReferences)
        {
            var match = platformAssemblies.FirstOrDefault(candidate =>
                string.Equals(Path.GetFileNameWithoutExtension(candidate), reference, StringComparison.OrdinalIgnoreCase));
            if (match is not null && !references.Contains(match, StringComparer.OrdinalIgnoreCase))
            {
                references.Add(match);
            }
        }
    }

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

    private static string? ResolveScriptPath(string script)
    {
        var candidates = new List<string> { script };
        if (!Path.HasExtension(script))
        {
            candidates.Add(script + ".linq");
        }

        var scriptsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "LINQPad Scripts");
        candidates.AddRange(candidates.ToArray().Select(candidate => Path.Combine(scriptsRoot, candidate)));

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    private sealed class ConnectionFileDto
    {
        public List<ConnectionInfo>? Connections { get; set; }
    }
}
