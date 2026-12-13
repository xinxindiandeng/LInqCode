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
    // SQL 直跑与包恢复：两条旁路，失败都用同一套退出码语义。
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
            error.WriteLine("SQL 查询需要通过 -cx 指定连接，或在脚本头部保存连接。");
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

        var packages = document.EffectiveNuGetReferences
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
}
