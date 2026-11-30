using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Mcp;

/// <summary>MCP 配置只保存启动命令/参数/端点，不保存环境变量或密钥正文。</summary>
public sealed partial class FileAiMcpSettingsService : IAiMcpSettingsService, IDisposable
{
    private const int MaxServers = 32;
    private const int MaxArguments = 32;
    private const int MaxArgumentChars = 1024;
    private const int MaxCommandChars = 1024;
    private const int MaxNameChars = 64;
    private const int MaxFileBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly ILogger<FileAiMcpSettingsService> _logger;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private IReadOnlyList<AiMcpServerConfig> _current;

    public FileAiMcpSettingsService(
        AiModuleOptions options,
        ILogger<FileAiMcpSettingsService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        FilePath = Path.Combine(options.DataRoot, "mcp.json");
        Directory.CreateDirectory(options.DataRoot);
        _logger = logger ?? NullLogger<FileAiMcpSettingsService>.Instance;
        _current = Load();
    }

    public string FilePath { get; }

    public IReadOnlyList<AiMcpServerConfig> Current => _current;

    public event EventHandler? Changed;

    public void Dispose() => _writeGate.Dispose();
}