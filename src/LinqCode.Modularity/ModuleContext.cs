using LinqCode.Abstractions.Modules;
using Microsoft.Extensions.Logging;

namespace LinqCode.Modularity;

internal sealed class ModuleLogger : IModuleLogger
{
    private readonly ILogger _logger;

    public ModuleLogger(ILogger logger)
    {
        _logger = logger;
    }

    public void Info(string message) => _logger.LogInformation("{Message}", message);

    public void Warn(string message, Exception? exception = null) =>
        _logger.LogWarning(exception, "{Message}", message);

    public void LogError(string message, Exception? exception = null) =>
        _logger.LogError(exception, "{Message}", message);
}

internal sealed class ModuleContext : IModuleContext
{
    public ModuleContext(
        ModuleDescriptor descriptor,
        IServiceProvider services,
        IContributionRegistry contributions,
        IModuleLogger logger)
    {
        Descriptor = descriptor;
        Services = services;
        Contributions = contributions;
        Logger = logger;
    }

    public ModuleDescriptor Descriptor { get; }

    public IServiceProvider Services { get; }

    public IContributionRegistry Contributions { get; }

    public IModuleLogger Logger { get; }
}
