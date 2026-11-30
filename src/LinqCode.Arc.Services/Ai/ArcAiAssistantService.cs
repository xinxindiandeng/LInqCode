using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;

namespace LinqCode.Arc.Services.Ai;

/// <summary>壳层拿这一份就能建面板、改设置、测连接；密钥仍只经过 ISecretStore。</summary>
public sealed class ArcAiAssistantService
{
    private readonly Action<Action>? _post;

    public ArcAiAssistantService(
        IAiAssistant assistant,
        IAiSettingsService settings,
        IAiEditApplier editApplier,
        Action<Action>? post = null,
        ArcApprovalPrompt? approval = null)
    {
        Assistant = assistant ?? throw new ArgumentNullException(nameof(assistant));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        EditApplier = editApplier ?? throw new ArgumentNullException(nameof(editApplier));
        _post = post;
        Approval = approval;
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public IAiAssistant Assistant { get; }

    public IAiSettingsService Settings { get; }

    public IAiEditApplier EditApplier { get; }

    /// <summary>写/运行工具的审批入口；壳层挂上对话框后才会真正放行。</summary>
    public ArcApprovalPrompt? Approval { get; }

    public AiProfile? ActiveProfile => Settings.Current.ActiveProfile;

    public ArcAiPanelModel CreatePanel(ArcDocument document) =>
        new(document, Assistant, Settings, EditApplier, _post);

    public Task SetApiKeyAsync(string apiKey, CancellationToken cancellationToken)
    {
        var profile = ActiveProfile ??
            throw new InvalidOperationException(Loc("Ai.NoEndpoint", "尚未配置 AI 端点与模型。"));
        return Settings.SetApiKeyAsync(profile.Id, apiKey, cancellationToken);
    }

    public Task<AiConnectionTestResult> TestAsync(CancellationToken cancellationToken)
    {
        var profile = ActiveProfile ??
            throw new InvalidOperationException(Loc("Ai.NoEndpoint", "尚未配置 AI 端点与模型。"));
        return Settings.TestAsync(profile.Id, cancellationToken);
    }

    public async Task SaveProfileAsync(
        string endpoint,
        string model,
        CancellationToken cancellationToken)
    {
        var current = Settings.Current;
        var profile = current.ActiveProfile;
        var updated = new AiProfile(
            profile?.Id ?? "arc-default",
            profile?.Name ?? "Arc",
            endpoint.Trim(),
            model.Trim(),
            profile?.KeyReference ?? "ai.api-key",
            profile?.Temperature,
            profile?.MaxOutputTokens ?? 2048,
            profile?.RequestTimeoutSeconds ?? 120);
        await Settings.SaveAsync(new AiSettingsSnapshot(updated.Id, [updated]), cancellationToken)
            .ConfigureAwait(true);
    }
}
