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
}
