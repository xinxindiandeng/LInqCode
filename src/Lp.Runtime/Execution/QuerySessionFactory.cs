using Lp.Abstractions.Connections;
using Lp.Abstractions.Execution;
using Lp.Abstractions.Results;
using Lp.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging;

namespace Lp.Runtime.Execution;

public sealed class QuerySessionFactory : IQuerySessionFactory
{
    private readonly ILoggerFactory? _loggerFactory;
    private readonly FormatOptions _formatOptions;
    private readonly IQueryConnectionFactory? _connectionFactory;
    private readonly IErrorReporter? _reporter;

    public QuerySessionFactory(
        ILoggerFactory? loggerFactory = null,
        FormatOptions? formatOptions = null,
        IQueryConnectionFactory? connectionFactory = null,
        IErrorReporter? reporter = null)
    {
        _loggerFactory = loggerFactory;
        _formatOptions = formatOptions ?? FormatOptions.Default;
        _connectionFactory = connectionFactory;
        _reporter = reporter;
    }

    public IQuerySession Create(ExecutionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.UseProcessIsolation)
        {
            return new LocalQuerySession(options, _formatOptions, _connectionFactory);
        }

        var hostPath = options.HostPath ?? Path.Combine(AppContext.BaseDirectory, "Lp.Host.exe");
        if (!File.Exists(hostPath))
        {
            return new LocalQuerySession(options, _formatOptions, _connectionFactory);
        }

        var logger = _loggerFactory?.CreateLogger<ProcessQuerySession>();
        return new ProcessQuerySession(options, logger, _formatOptions, _connectionFactory, _reporter);
    }
}
