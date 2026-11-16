using Lp.Abstractions.Execution;

namespace Lp.Abstractions.Results;

public interface IResultSink
{
    Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken);

    Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken);
}
