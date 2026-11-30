using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Storage;
using LinqCode.AI.Safety;

namespace LinqCode.AI.Settings;

/// <summary>
/// 多配置 AI 设置；JSON 只保存端点和密钥引用，密钥正文始终落在 ISecretStore。
/// </summary>
public sealed partial class AiSettingsService : IAiSettingsService, IDisposable
{
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly AiModuleOptions _options;
    private readonly ISecretStore? _secrets;
    private readonly EndpointValidator _validator;
    private readonly HttpMessageHandler? _handler;
    private readonly string _path;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private AiSettingsSnapshot _current;

    public AiSettingsService(
        AiModuleOptions options,
        EndpointValidator validator,
        ISecretStore? secrets = null,
        HttpMessageHandler? handler = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _secrets = secrets;
        _handler = handler;
        Directory.CreateDirectory(options.DataRoot);
        _path = Path.Combine(options.DataRoot, "settings.json");
        _current = Load();
    }

    public AiSettingsSnapshot Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public event EventHandler? Changed;

    public void Dispose() => _writeGate.Dispose();
}