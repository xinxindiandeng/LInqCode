using System.Text.Json;
using Lp.Abstractions.Ai;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lp.AI.Mcp;

/// <summary>MCP 配置只保存启动命令/参数/端点，不保存环境变量或密钥正文。</summary>
public sealed class FileAiMcpSettingsService : IAiMcpSettingsService, IDisposable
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

    public async Task SaveAsync(
        IReadOnlyList<AiMcpServerConfig> servers,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var normalized = NormalizeServers(servers);
        var json = JsonSerializer.Serialize(new McpConfigState(1, normalized.ToList()), JsonOptions);
        if (json.Length > MaxFileBytes)
        {
            throw new InvalidOperationException("MCP 配置超过 1 MB 上限。");
        }

        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(FilePath) && IsReparsePoint(FilePath))
            {
                throw new InvalidOperationException("MCP 配置文件是符号链接，已拒绝写入。");
            }

            var temporary = FilePath + ".tmp";
            await File.WriteAllTextAsync(temporary, json, cancellationToken);
            File.Move(temporary, FilePath, overwrite: true);
            _current = normalized;
        }
        finally
        {
            _writeGate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private IReadOnlyList<AiMcpServerConfig> Load()
    {
        if (!File.Exists(FilePath) || IsReparsePoint(FilePath))
        {
            return [];
        }

        try
        {
            var info = new FileInfo(FilePath);
            if (info.Length > MaxFileBytes)
            {
                _logger.LogWarning("MCP 配置超过上限，已忽略。");
                return [];
            }

            var state = JsonSerializer.Deserialize<McpConfigState>(
                File.ReadAllText(FilePath),
                JsonOptions);
            if (state?.Servers is null)
            {
                return [];
            }

            var result = new List<AiMcpServerConfig>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var server in state.Servers)
            {
                try
                {
                    var normalized = NormalizeServer(server, result.Count);
                    if (seen.Add(normalized.Id))
                    {
                        result.Add(normalized);
                    }
                }
                catch (Exception exception) when (
                    exception is ArgumentException or InvalidOperationException)
                {
                    _logger.LogWarning("忽略无效 MCP 配置项 {Name}: {Error}", server?.Name, exception.Message);
                }
            }

            return result;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning("MCP 配置读取失败: {Error}", exception.Message);
            return [];
        }
    }

    private static IReadOnlyList<AiMcpServerConfig> NormalizeServers(
        IReadOnlyList<AiMcpServerConfig> servers)
    {
        if (servers.Count > MaxServers)
        {
            throw new InvalidOperationException($"MCP 服务器不能超过 {MaxServers} 个。");
        }

        var result = new List<AiMcpServerConfig>(servers.Count);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var server in servers)
        {
            var normalized = NormalizeServer(server, result.Count);
            if (!ids.Add(normalized.Id))
            {
                throw new InvalidOperationException($"MCP 服务器 ID 重复：{normalized.Id}");
            }

            result.Add(normalized);
        }

        return result;
    }

    private static AiMcpServerConfig NormalizeServer(AiMcpServerConfig? server, int index)
    {
        if (server is null)
        {
            throw new ArgumentException("MCP 服务器配置为空。");
        }

        var name = NormalizeName(server.Name);
        var transport = (server.Transport ?? string.Empty).Trim().ToLowerInvariant();
        if (transport is not (AiMcpTransport.Stdio or AiMcpTransport.Http))
        {
            throw new InvalidOperationException($"不支持的 MCP 传输：{server.Transport}");
        }

        var id = NormalizeId(server.Id, name, index);
        if (transport == AiMcpTransport.Stdio)
        {
            var command = NormalizeCommand(server.Command);
            var arguments = NormalizeArguments(server.Arguments);
            var workingDirectory = (server.WorkingDirectory ?? string.Empty).Trim();
            if (workingDirectory.Length > 0 && workingDirectory.Contains('\0'))
            {
                throw new InvalidOperationException("MCP 工作目录包含非法字符。");
            }

            return new AiMcpServerConfig(
                id,
                name,
                transport,
                command,
                arguments,
                workingDirectory,
                string.Empty,
                server.Enabled);
        }

        var uri = McpEndpointGuard.Validate(server.Endpoint);
        return new AiMcpServerConfig(
            id,
            name,
            transport,
            string.Empty,
            [],
            string.Empty,
            uri.AbsoluteUri,
            server.Enabled);
    }

    private static string NormalizeId(string? id, string name, int index)
    {
        var value = (id ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0)
        {
            value = Slug(name);
            if (value.Length == 0)
            {
                value = "server";
            }

            if (index > 0)
            {
                value += "-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        if (value.Length > 32 ||
            !char.IsAsciiLetterOrDigit(value[0]) ||
            value.Any(character =>
                !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')))
        {
            throw new InvalidOperationException(
                "MCP 服务器 ID 只能包含小写字母、数字、短横线和下划线，且不超过 32 个字符。");
        }

        return value;
    }

    private static string Slug(string name)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var character in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(character);
            }
            else if (character is ' ' or '-' or '_' && builder.Length > 0 &&
                     builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        return builder.ToString().Trim('-');
    }

    private static string NormalizeName(string? name)
    {
        var value = (name ?? string.Empty).ReplaceLineEndings(" ").Trim();
        if (value.Length == 0)
        {
            return "MCP Server";
        }

        return value.Length <= MaxNameChars ? value : value[..MaxNameChars];
    }

    private static string NormalizeCommand(string? command)
    {
        var value = (command ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            throw new InvalidOperationException("stdio MCP 服务器必须填写启动命令。");
        }

        if (value.Length > MaxCommandChars || value.IndexOfAny(['\0', '\r', '\n']) >= 0)
        {
            throw new InvalidOperationException("MCP 启动命令过长或包含换行。");
        }

        return value;
    }

    private static IReadOnlyList<string> NormalizeArguments(IReadOnlyList<string>? arguments)
    {
        if (arguments is null)
        {
            return [];
        }

        if (arguments.Count > MaxArguments)
        {
            throw new InvalidOperationException($"MCP 启动参数不能超过 {MaxArguments} 个。");
        }

        var result = new List<string>(arguments.Count);
        foreach (var argument in arguments)
        {
            var value = argument ?? string.Empty;
            if (value.Length == 0)
            {
                continue;
            }

            if (value.Length > MaxArgumentChars || value.IndexOfAny(['\0', '\r', '\n']) >= 0)
            {
                throw new InvalidOperationException("MCP 启动参数过长或包含换行。");
            }

            result.Add(value);
        }

        return result;
    }

    private static bool IsReparsePoint(string path) =>
        File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public void Dispose() => _writeGate.Dispose();

    private sealed record McpConfigState(int Version, List<AiMcpServerConfig> Servers);
}