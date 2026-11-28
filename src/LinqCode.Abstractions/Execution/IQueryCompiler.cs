using LinqCode.Core.Queries;

namespace LinqCode.Abstractions.Execution;

public interface IQueryCompiler
{
    Task<CompileResult> CompileAsync(QueryDocument document, CompileOptions options, CancellationToken cancellationToken);
}
