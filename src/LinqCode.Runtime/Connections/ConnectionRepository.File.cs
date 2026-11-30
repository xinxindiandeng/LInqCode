using System.Text.Json;
using System.Text.Json.Serialization;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Runtime.Connections;

public sealed partial class ConnectionRepository : IConnectionRepository
{
    // 文件模型：版本号 + 连接数组，供 JSON 序列化。
    private sealed class ConnectionFile
    {
        public int Version { get; set; } = CurrentVersion;

        public List<ConnectionInfo> Connections { get; set; } = [];
    }
}
