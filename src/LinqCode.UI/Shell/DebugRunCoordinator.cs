using System.IO;
using System.Text.Json;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.UI.Debugging;

namespace LinqCode.UI.Shell;

/// <summary>调试启动需要的主视图能力。</summary>
internal interface IDebugHost
{
    QueryTabViewModel? SelectedTab { get; }

    bool IsRunning { get; }

    DebuggerViewModel Debugger { get; }

    string StatusText { get; set; }
}

internal sealed record DebugRunServices(
    IQueryCompiler Compiler,
    ILocalizer Localizer,
    IErrorReporter Reporter);

/// <summary>调试会话的启动与停止：编译带 PDB 的产物、写调试请求、交给 netcoredbg。</summary>
internal sealed class DebugRunCoordinator
{
    private static readonly JsonSerializerOptions RequestJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly IDebugHost _host;
    private readonly DebugRunServices _services;
    private readonly ReferenceResolver _references;

    public DebugRunCoordinator(IDebugHost host, DebugRunServices services, ReferenceResolver references)
    {
        _host = host;
        _services = services;
        _references = references;
    }

    private sealed record DebugLaunch(DebugLaunchOptions Options, BreakpointSpec[] Breakpoints);

    /// <param name="runToCursorLine">
    /// 「运行到光标」的光标行（1 基）。为空时按常规调试启动，先停在用户代码第一行。
    /// </param>
    public async Task StartAsync(int? runToCursorLine = null)
    {
        var tab = _host.SelectedTab;
        if (tab is null || _host.IsRunning || _host.Debugger.IsActive)
        {
            return;
        }

        var document = tab.Document;
        if (QueryKindDetector.Detect(document) == QueryKind.Sql)
        {
            ReportUnsupported(tab);
            return;
        }

        tab.ClearResults();
        tab.EnsureResultsVisible();
        tab.HasDebugSession = true;
        tab.DebugSessionRan = false;
        tab.IsDebugging = true;
        _host.StatusText = _services.Localizer["Debug.State.Starting"];

        await LaunchAsync(tab, document, runToCursorLine).ConfigureAwait(true);
    }

    private async Task LaunchAsync(QueryTabViewModel tab, QueryDocument document, int? runToCursorLine)
    {
        try
        {
            if (await PrepareAsync(tab, document, runToCursorLine).ConfigureAwait(true) is not { } launch)
            {
                return;
            }

            // netcoredbg 以托管入口启动调试目标；宿主再按请求执行编译产物。
            await _host.Debugger.StartAsync(tab, launch.Options, launch.Breakpoints, CancellationToken.None)
                .ConfigureAwait(true);
            tab.DebugSessionRan = true;
            _host.StatusText = _services.Localizer["Debug.State.Running"];
        }
        catch (OperationCanceledException)
        {
            tab.IsDebugging = false;
            _host.StatusText = _services.Localizer["Results.Cancelled"];
        }
        catch (DebugSessionException ex)
        {
            tab.IsDebugging = false;
            tab.AddChunk(ResultChunkFactory.Error(
                tab,
                _services.Localizer["Error.DebugFailed"],
                ex.Message,
                ex.ToString(),
                ResultChunkFactory.UiError.DebugStartFailed));
            _host.StatusText = _services.Localizer["Error.DebugFailed"];
        }
        catch (Exception ex)
        {
            var reportId = _services.Reporter.Report(ex, "StartDebug");
            tab.IsDebugging = false;
            tab.AddChunk(ResultChunkFactory.Error(
                tab,
                _services.Localizer["Error.Unexpected"],
                $"{ex.Message} (Report {reportId})",
                ex.ToString()));
            _host.StatusText = _services.Localizer["Error.Unexpected"];
        }
    }

    public void OnBreakpointsChanged(QueryTabViewModel tab) => _host.Debugger.OnBreakpointsChanged(tab);

    public async Task StopAsync(string scope)
    {
        try
        {
            await _host.Debugger.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, scope);
        }
    }

    private async Task<DebugLaunch?> PrepareAsync(
        QueryTabViewModel tab,
        QueryDocument document,
        int? runToCursorLine)
    {
        var queryDirectory = string.IsNullOrEmpty(tab.FilePath)
            ? Environment.CurrentDirectory
            : Path.GetDirectoryName(Path.GetFullPath(tab.FilePath))!;

        var references = await _references.ResolveAsync(tab, document, CancellationToken.None).ConfigureAwait(true);
        if (references is null)
        {
            tab.IsDebugging = false;
            return null;
        }

        // 调试编译需要真实源码路径：PDB 行号与编辑器一一对应，netcoredbg 才能高亮执行行。
        var debugDirectory = Path.Combine(Path.GetTempPath(), "LinqCode.Debug");
        Directory.CreateDirectory(debugDirectory);
        var sourcePath = Path.Combine(debugDirectory, tab.QueryId + ".linq");
        await File.WriteAllTextAsync(sourcePath, document.Code).ConfigureAwait(true);

        if (await CompileAsync(tab, document, queryDirectory, sourcePath, references).ConfigureAwait(true) is not { } query)
        {
            return null;
        }

        var requestPath = Path.Combine(debugDirectory, tab.QueryId + ".debug.json");
        await WriteRequestAsync(tab, query, requestPath).ConfigureAwait(true);

        var breakpoints = tab.Breakpoints
            .Select(line => new BreakpointSpec(line))
            .ToArray();

        return new DebugLaunch(CreateOptions(query, sourcePath, requestPath, runToCursorLine), breakpoints);
    }

    private async Task<CompiledQuery?> CompileAsync(
        QueryTabViewModel tab,
        QueryDocument document,
        string queryDirectory,
        string sourcePath,
        IReadOnlyList<string> references)
    {
        var options = new CompileOptions
        {
            QueryDirectory = queryDirectory,
            AdditionalReferences = references.ToArray(),
            EmitPdb = true,
            Optimize = false,
            SourcePath = sourcePath,
            RuntimeVersion = document.Header.RuntimeVersion,
        };

        var result = await _services.Compiler.CompileAsync(document, options, CancellationToken.None)
            .ConfigureAwait(true);

        if (!result.IsSuccess || result.Query is null)
        {
            ResultChunkFactory.AddDiagnostics(tab, result, _services.Localizer);
            tab.IsDebugging = false;
            _host.StatusText = _services.Localizer["Error.CompileFailed"];
            return null;
        }

        tab.SetCompiledQuery(result.Query);
        return result.Query;
    }

    private static Task WriteRequestAsync(QueryTabViewModel tab, CompiledQuery query, string requestPath)
    {
        var request = new
        {
            queryId = tab.QueryId,
            assemblyPath = query.AssemblyPath,
            pdbPath = query.PdbPath,
            entryTypeName = query.EntryTypeName,
            entryMethodName = query.EntryMethodName,
            isProgram = query.IsProgram,
            autoDumpResult = query.AutoDumpResult,
        };

        return File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request, RequestJson));
    }

    private static DebugLaunchOptions CreateOptions(
        CompiledQuery query,
        string sourcePath,
        string requestPath,
        int? runToCursorLine) => new()
    {
        ProgramPath = Path.Combine(AppContext.BaseDirectory, "LinqCode.Host.dll"),
        ProgramArguments = ["--debug-run", requestPath],
        WorkingDirectory = AppContext.BaseDirectory,
        SourcePath = sourcePath.Replace('\\', '/'),
        // 默认像 dnspy 一样先停在用户代码第一行，再由调试指令推进；
        // 「运行到光标」则直接把这个入口断点放到光标行——同一个机制，只是落点不同。
        RunToLine = runToCursorLine is > 0
            ? runToCursorLine
            : query.FirstExecutableLine > 0
                ? query.FirstExecutableLine
                : null,
        TimeoutMs = 20000,
    };

    private void ReportUnsupported(QueryTabViewModel tab)
    {
        tab.AddChunk(ResultChunkFactory.Error(
            tab,
            _services.Localizer["Error.DebugUnsupported"],
            _services.Localizer["Error.DebugUnsupportedDetail"],
            null,
            ResultChunkFactory.UiError.DebugUnsupported));
        _host.StatusText = _services.Localizer["Error.DebugUnsupported"];
    }
}
