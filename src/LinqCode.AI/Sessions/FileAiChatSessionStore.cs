using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Sessions;

/// <summary>
/// 会话按 GUID 存放在独立目录，原子替换写入；只接受 user/assistant 文本，推理与工具数据永不落盘。
/// </summary>
public sealed partial class FileAiChatSessionStore : IAiChatSessionStore, IDisposable
{
    private const int MaxSessions = 200;
    private const int MaxTurns = 400;
    private const int MaxTurnChars = 64 * 1024;
    private const int MaxSessionChars = 512 * 1024;
    private const int MaxTitleChars = 80;
    private const int MaxFileBytes = 4 * 1024 * 1024;
    private const string DefaultTitle = "Session";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly ILogger<FileAiChatSessionStore> _logger;
    private readonly string _statePath;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public FileAiChatSessionStore(
        AiModuleOptions options,
        ILogger<FileAiChatSessionStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        RootDirectory = Path.Combine(options.DataRoot, "sessions");
        _statePath = Path.Combine(options.DataRoot, "sessions-state.json");
        Directory.CreateDirectory(RootDirectory);
        _logger = logger ?? NullLogger<FileAiChatSessionStore>.Instance;
    }

    public string RootDirectory { get; }

    public void Dispose() => _writeGate.Dispose();
}