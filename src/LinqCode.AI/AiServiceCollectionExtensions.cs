using LinqCode.Abstractions.Ai;
using LinqCode.AI.Approval;
using LinqCode.AI.Chat;
using LinqCode.AI.InlineEdit;
using LinqCode.AI.Mcp;
using LinqCode.AI.Memory;
using LinqCode.AI.Sessions;
using LinqCode.AI.Providers;
using LinqCode.AI.Safety;
using LinqCode.AI.Settings;
using LinqCode.AI.Skills;
using LinqCode.AI.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace LinqCode.AI;

public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddLpAi(
        this IServiceCollection services,
        AiModuleOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddSingleton(options);
        services.TryAddSingleton<EndpointValidator>();
        services.TryAddSingleton<IAiSettingsService, AiSettingsService>();
        services.TryAddSingleton<IAiSkillCatalog, FileAiSkillCatalog>();
        services.TryAddSingleton<IAiMemoryStore, FileAiMemoryStore>();
        services.TryAddSingleton<IAiChatSessionStore, FileAiChatSessionStore>();
        services.TryAddSingleton<IAiMcpSettingsService, FileAiMcpSettingsService>();
        services.TryAddSingleton<IMcpConnectionFactory, McpSdkConnectionFactory>();
        services.TryAddSingleton<IAiChatClientProvider, AiChatClientProvider>();
        services.TryAddSingleton<IScriptWorkspace, EmptyScriptWorkspace>();
        services.TryAddSingleton<IAiApprovalPrompt, DenyAllApprovalPrompt>();
        services.TryAddSingleton<ApprovalGate>();
        services.TryAddSingleton<EditProposalService>();
        services.TryAddSingleton<IAiEditApplier>(sp => sp.GetRequiredService<EditProposalService>());
        services.TryAddSingleton<AiToolCatalog>();
        services.TryAddSingleton(sp => new AiMcpService(
            sp.GetRequiredService<IAiMcpSettingsService>(),
            sp.GetRequiredService<ApprovalGate>(),
            sp.GetRequiredService<IMcpConnectionFactory>(),
            sp.GetRequiredService<AiModuleOptions>(),
            sp.GetRequiredService<ILogger<AiMcpService>>()));
        services.TryAddSingleton<IAiMcpService>(sp => sp.GetRequiredService<AiMcpService>());
        services.TryAddSingleton<IAiAssistant, AiChatService>();
        services.TryAddSingleton<IAiInlineCompletion, AiInlineCompletionService>();
        return services;
    }
}