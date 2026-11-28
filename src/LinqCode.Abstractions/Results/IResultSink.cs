using LinqCode.Abstractions.Execution;

namespace LinqCode.Abstractions.Results;

public interface IResultSink
{
    Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken);

    Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken);
}
