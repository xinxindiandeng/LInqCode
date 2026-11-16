using Lp.Core.Queries;

namespace Lp.Abstractions.Execution;

public interface IQueryCompiler
{
    Task<CompileResult> CompileAsync(QueryDocument document, CompileOptions options, CancellationToken cancellationToken);
}
