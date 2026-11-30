using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Storage;
using LinqCode.AI.Safety;

namespace LinqCode.AI.Settings;

public sealed partial class AiSettingsService : IAiSettingsService, IDisposable
{
    // 写入：设置落盘、API key 进 ISecretStore（不进 JSON）、查询是否已配 key。四段共用同一把写闸门。
    public async Task SaveAsync(AiSettingsSnapshot snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var normalized = Normalize(snapshot);
        // 写盘串行化：并发保存会同时写同一个临时文件，产生 IOException 或损坏的目标文件。
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteFileAsync(normalized, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }

        lock (_gate)
        {
            _current = normalized;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SetApiKeyAsync(
        string profileId,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var profile = FindProfile(profileId) ??
            throw new ArgumentException($"未知的 AI 配置：{profileId}", nameof(profileId));
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("API Key 不能为空", nameof(apiKey));
        }

        if (_secrets is not { IsAvailable: true })
        {
            throw new SecretStoreUnavailableException();
        }

        await _secrets.SetAsync(profile.KeyReference, apiKey.Trim(), cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<bool> HasApiKeyAsync(string profileId, CancellationToken cancellationToken)
    {
        var profile = FindProfile(profileId);
        if (profile is null || _secrets is not { IsAvailable: true })
        {
            return false;
        }

        var value = await _secrets.GetAsync(profile.KeyReference, cancellationToken).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(value);
    }

    private async Task WriteFileAsync(AiSettingsSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (File.Exists(_path) && PathSafety.IsReparsePoint(_path))
        {
            throw new InvalidOperationException("AI 设置文件是符号链接，已拒绝写入。");
        }

        var file = new SettingsFile(SchemaVersion, snapshot.ActiveProfileId, snapshot.Profiles.ToList());
        var json = JsonSerializer.Serialize(file, JsonOptions);
        await AtomicFile.WriteAllTextAsync(_path, json, cancellationToken).ConfigureAwait(false);
    }
}