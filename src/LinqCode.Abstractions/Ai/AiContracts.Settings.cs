using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Semantic;

namespace LinqCode.Abstractions.Ai;

// 设置与技能：模型配置快照、连通性测试、技能目录。
public sealed record AiProfile(
    string Id,
    string Name,
    string Endpoint,
    string Model,
    string KeyReference,
    float? Temperature,
    int MaxOutputTokens,
    int RequestTimeoutSeconds,
    bool Enabled = true);

public sealed record AiSettingsSnapshot(
    string ActiveProfileId,
    IReadOnlyList<AiProfile> Profiles)
{
    public AiProfile? ActiveProfile =>
        Profiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, ActiveProfileId, StringComparison.OrdinalIgnoreCase)) ??
        (Profiles.Count > 0 ? Profiles[0] : null);
}

public sealed record AiConnectionTestResult(bool Success, string Message);

/// <summary>AI 配置端口；密钥正文只通过 ISecretStore 读写，不进入 settings JSON。</summary>
public interface IAiSettingsService
{
    AiSettingsSnapshot Current { get; }

    event EventHandler? Changed;

    Task SaveAsync(AiSettingsSnapshot snapshot, CancellationToken cancellationToken);

    Task SetApiKeyAsync(string profileId, string apiKey, CancellationToken cancellationToken);

    Task<bool> HasApiKeyAsync(string profileId, CancellationToken cancellationToken);

    Task<AiConnectionTestResult> TestAsync(string profileId, CancellationToken cancellationToken);
}

public sealed record AiSkillInfo(
    string Id,
    string Name,
    string Description,
    string Version,
    IReadOnlyList<string> Triggers,
    bool Enabled,
    bool BuiltIn,
    string? Error = null);

/// <summary>技能只提供提示词与只读说明，不加载程序集、不执行脚本。</summary>
public interface IAiSkillCatalog
{
    string RootDirectory { get; }

    Task<IReadOnlyList<AiSkillInfo>> ListAsync(CancellationToken cancellationToken);

    Task<string?> LoadPromptAsync(string skillId, CancellationToken cancellationToken);

    Task SetEnabledAsync(string skillId, bool enabled, CancellationToken cancellationToken);
}
