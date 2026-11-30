using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Semantic;

namespace LinqCode.Abstractions.Ai;

// 长期记忆：对外只暴露条目摘要与读写接口。
public sealed record AiMemoryInfo(
    string Name,
    long Length,
    bool IsActive,
    DateTimeOffset Modified);

/// <summary>长期记忆端口；实现负责路径沙箱、大小上限、备份与原子写入。</summary>
public interface IAiMemoryStore
{
    string RootDirectory { get; }

    Task<IReadOnlyList<AiMemoryInfo>> ListAsync(CancellationToken cancellationToken);

    Task<string?> ReadAsync(string name, CancellationToken cancellationToken);

    Task<string?> ReadActiveAsync(CancellationToken cancellationToken);

    Task WriteAsync(string name, string content, bool append, CancellationToken cancellationToken);

    Task SetActiveAsync(string name, CancellationToken cancellationToken);

    Task DeleteAsync(string name, CancellationToken cancellationToken);

    int MaxChars { get; }
}
