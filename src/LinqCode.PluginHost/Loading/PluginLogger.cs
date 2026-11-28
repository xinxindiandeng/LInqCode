using LinqCode.Extensibility;
using Microsoft.Extensions.Logging;

namespace LinqCode.PluginHost.Loading;

/// <summary>插件日志：统一加 pluginId 前缀，走宿主的脱敏日志管线。</summary>
internal sealed class PluginLogger : IPluginLogger
{
    private readonly ILogger _logger;
    private readonly string _pluginId;

    public PluginLogger(ILogger logger, string pluginId)
    {
        _logger = logger;
        _pluginId = pluginId;
    }

    public void Debug(string message) => _logger.LogDebug("[{PluginId}] {Message}", _pluginId, message);

    public void Info(string message) => _logger.LogInformation("[{PluginId}] {Message}", _pluginId, message);

    public void Warn(string message, Exception? exception = null) =>
        _logger.LogWarning(exception, "[{PluginId}] {Message}", _pluginId, message);

    public void LogError(string message, Exception? exception = null) =>
        _logger.LogError(exception, "[{PluginId}] {Message}", _pluginId, message);
}
