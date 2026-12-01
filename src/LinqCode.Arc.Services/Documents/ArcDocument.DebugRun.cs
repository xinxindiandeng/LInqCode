using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Documents;

public partial class ArcDocument
{
    /// <summary>
    /// 编译带 PDB 的产物并把会话交给 netcoredbg：先停在用户代码第一行，再由调试指令推进。
    /// </summary>
    /// <param name="runToCursorLine">
    /// 「运行到光标」的光标行（1 基）：非空时启动后直接跑到该行，不再先停在第一行。
    /// </param>
    public async Task StartDebugAsync(int? runToCursorLine = null)
    {
        if (IsRunning || Debug.IsActive)
        {
            return;
        }

        if (!Debug.IsAvailable)
        {
            Add(new ErrorResult(
                Loc("Debug.NotAvailable", "调试不可用"),
                Loc("Debug.NoSessionFactory", "组合根没有注入调试会话工厂，请检查 LinqCode.Debugger 的装配。")));
            HasError = true;
            StatusText = Loc("Debug.NotAvailable", "调试不可用");
            return;
        }

        if (IsSqlQuery)
        {
            Add(new ErrorResult(
                Loc("Debug.NotSupportedSql", "不支持调试"),
                Loc("Debug.NotSupportedSqlDetail", "SQL 查询没有可调试的托管代码；请切换为 C# 查询。")));
            HasError = true;
            StatusText = Loc("Debug.NotSupportedSql", "不支持调试");
            return;
        }

        StatusText = Loc("Debug.Starting", "调试启动中…");
        HasError = false;
        _ranCode = Code;
        ClearResults();
        RaiseStalenessChanged();
        // 调试面板与编辑器是一体的：启动时把输出区让给「调试」页，并保证输出区展开。
        Settings.IsResultsVisible = true;
        ForEachOutput(o => o.SelectDebugTab());

        try
        {
            var document = ParseForEdit();
            if (_languageOverride is { } overridden)
            {
                document.Header.SetKind(overridden);
            }

            // 调试编译需要真实源码路径：PDB 行号与编辑器一一对应，netcoredbg 才能高亮执行行。
            var debugDirectory = Path.Combine(Path.GetTempPath(), "LinqCode.Arc.Debug");
            Directory.CreateDirectory(debugDirectory);
            var sourcePath = Path.Combine(debugDirectory, _debugId + ".linq");
            await File.WriteAllTextAsync(sourcePath, Code).ConfigureAwait(true);

            var compileOptions = new CompileOptions
            {
                QueryDirectory = _executionOptions.WorkingDirectory ?? Environment.CurrentDirectory,
                EmitPdb = true,
                Optimize = false,
                SourcePath = sourcePath,
                RuntimeVersion = Runtime.Version ?? document.Header.RuntimeVersion,
                AdditionalReferences = HeaderReferences.Compose(
                    document.Header,
                    await RestoreNuGetAsync(CancellationToken.None).ConfigureAwait(true)),
            };

            var compiled = await _compiler
                .CompileAsync(document, compileOptions, CancellationToken.None)
                .ConfigureAwait(true);

            if (!compiled.IsSuccess || compiled.Query is null)
            {
                AddDiagnostics(compiled.Diagnostics);
                HasError = true;
                StatusText = Loc("Run.CompileFailed", "编译失败");
                return;
            }

            _compiledAssemblyPath = compiled.Query.AssemblyPath;
            var requestPath = Path.Combine(debugDirectory, _debugId + ".debug.json");
            await WriteDebugRequestAsync(compiled.Query, requestPath).ConfigureAwait(true);

            var options = new DebugLaunchOptions
            {
                // netcoredbg 以托管入口启动调试目标；宿主再按请求执行编译产物。
                ProgramPath = Path.Combine(AppContext.BaseDirectory, "LinqCode.Host.dll"),
                ProgramArguments = ["--debug-run", requestPath],
                WorkingDirectory = AppContext.BaseDirectory,
                SourcePath = sourcePath.Replace('\\', '/'),
                // 常规调试停在第一执行行；「运行到光标」把同一个入口断点放到光标行。
                RunToLine = runToCursorLine is > 0
                    ? runToCursorLine
                    : compiled.Query.FirstExecutableLine > 0
                        ? compiled.Query.FirstExecutableLine
                        : null,
                TimeoutMs = 20000,
            };

            var specs = Breakpoints.Select(line => new BreakpointSpec(line)).ToArray();
            await Debug.StartAsync(this, options, specs, CancellationToken.None).ConfigureAwait(true);
            StatusText = Loc("Debug.Running", "调试中…");
        }
        catch (OperationCanceledException)
        {
            IsDebugging = false;
            StatusText = Loc("Run.Cancelled", "已取消");
        }
        catch (DebugSessionException ex)
        {
            IsDebugging = false;
            // 此时输出面板已切到「调试」页（见上方 SelectDebugTab）：失败原因必须写进调试页，
            // 否则只留在结果页会被切走的页签藏住，用户看到的是空白调试面板。
            Debug.ReportFailure(Loc("Debug.StartFailed", "调试启动失败") + ": " + ex.Message);
            Add(new ErrorResult(Loc("Debug.StartFailed", "调试启动失败"), ex.Message));
            HasError = true;
            StatusText = Loc("Debug.StartFailed", "调试启动失败");
        }
#pragma warning disable CA1031 // 调试启动失败必须给出可见回执：输出区不能因此把窗口带崩。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            IsDebugging = false;
            Debug.ReportFailure(Loc("Debug.StartFailed", "调试启动失败") + ": " + ex.Message);
            Add(new ErrorResult(Loc("Debug.StartFailed", "调试启动失败"), ex.Message));
            HasError = true;
            StatusText = Loc("Debug.StartFailed", "调试启动失败");
        }
    }

    /// <summary>
    /// 运行到光标（Ctrl+F10）：未启动时启动调试并直接跑到该行，已暂停时从当前位置跑过去。
    /// 两条路都只在适配器里短暂存在一个临时断点，不会出现在断点列表里。
    /// </summary>
    /// <param name="ignoreBreakpoints">
    /// 忽略已有断点：先把用户断点整批挂起（移入禁用集合），停下或结束后自动恢复。
    /// </param>
    public async Task RunToCursorAsync(int line, bool ignoreBreakpoints = false)
    {
        if (line < 1 || IsRunning)
        {
            return;
        }

        if (Debug.IsActive)
        {
            if (ignoreBreakpoints)
            {
                await Debug.RunToLineIgnoringBreakpointsAsync(line).ConfigureAwait(true);
            }
            else
            {
                await Debug.RunToLineAsync(line).ConfigureAwait(true);
            }

            return;
        }

        if (!ignoreBreakpoints)
        {
            await StartDebugAsync(line).ConfigureAwait(true);
            return;
        }

        DisableAllBreakpoints();
        Debug.RestoreBreakpointsAfterStop = true;
        await StartDebugAsync(line).ConfigureAwait(true);
        if (!Debug.IsActive)
        {
            // 启动失败（SQL 查询、适配器缺失等）：立刻恢复，别让断点一直挂着。
            Debug.RestoreBreakpointsAfterStop = false;
            EnableAllBreakpoints();
        }
    }

    /// <summary>结束当前调试会话（没有会话时是空操作）。</summary>
    public Task StopDebugAsync() => Debug.StopAsync();

    /// <summary>
    /// 设置下一语句（Ctrl+Shift+F10）：把执行点直接移到该行，不执行中间代码。
    /// <para>
    /// 与运行到光标不同，这里没有「未启动就先启动」的捷径——跳转只能发生在已经暂停的会话里，
    /// 未启动时由界面依据 <see cref="Debugging.ArcDebugController.CanSetNextStatement"/> 置灰入口。
    /// </para>
    /// </summary>
    public Task SetNextStatementAsync(int line) => Debug.SetNextStatementAsync(line);

    private static Task WriteDebugRequestAsync(CompiledQuery query, string requestPath)
    {
        var request = new
        {
            queryId = Path.GetFileNameWithoutExtension(requestPath),
            assemblyPath = query.AssemblyPath,
            pdbPath = query.PdbPath,
            entryTypeName = query.EntryTypeName,
            entryMethodName = query.EntryMethodName,
            isProgram = query.IsProgram,
            autoDumpResult = query.AutoDumpResult,
        };

        return File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request, DebugRequestJson));
    }

}
