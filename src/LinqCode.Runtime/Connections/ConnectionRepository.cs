using System.Text.Json;
using System.Text.Json.Serialization;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Runtime.Connections;

/// <summary>connections.json 的读写。明文密码在落盘前移入平台密钥库，导出默认脱敏。</summary>
public sealed partial class ConnectionRepository : IConnectionRepository
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions ExportOptions = new(AtomicFile.JsonOptions)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;
    private readonly ISecretStore _secrets;
    private readonly List<ConnectionInfo> _connections = [];
    private readonly List<string> _warnings = [];

    public ConnectionRepository(string path, ISecretStore secrets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(secrets);
        _path = Path.GetFullPath(path);
        _secrets = secrets;
    }

    public IReadOnlyList<ConnectionInfo> Connections => _connections;

    public IReadOnlyList<string> LastWarnings => _warnings;

    public ConnectionInfo? FindById(Guid id) =>
        _connections.FirstOrDefault(connection => connection.Id == id);

    public ConnectionInfo? FindByName(string name) =>
        _connections.FirstOrDefault(connection => string.Equals(connection.Name, name, StringComparison.OrdinalIgnoreCase));

    private static string KeyFor(Guid id) => "conn/" + id.ToString("D");

    private static string SecretRef(string key) => "secret://" + key;
}
