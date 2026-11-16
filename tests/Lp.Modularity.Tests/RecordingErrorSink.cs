using System.Collections.Concurrent;
using Lp.Diagnostics.ErrorReporting;

namespace Lp.Modularity.Tests;

internal sealed class RecordingErrorSink : IErrorSink
{
    private readonly ConcurrentQueue<ErrorReport> _reports = new();

    public IReadOnlyList<ErrorReport> Reports => _reports.ToArray();

    public void Write(ErrorReport report) => _reports.Enqueue(report);

    public void Flush()
    {
    }
}
