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
    // 辅助与文件模型：按 id 找 profile、落盘用的扁平结构。
    private AiProfile? FindProfile(string profileId) =>
        Current.Profiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, profileId, StringComparison.OrdinalIgnoreCase));

    private sealed record SettingsFile(
        int Version,
        string ActiveProfileId,
        List<AiProfile> Profiles);
}