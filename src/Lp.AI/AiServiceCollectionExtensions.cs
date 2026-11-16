using Lp.Abstractions.Ai;
using Lp.AI.Approval;
using Lp.AI.Chat;
using Lp.AI.InlineEdit;
using Lp.AI.Mcp;
using Lp.AI.Memory;
using Lp.AI.Sessions;
using Lp.AI.Providers;
using Lp.AI.Safety;
using Lp.AI.Settings;
using Lp.AI.Skills;
using Lp.AI.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Lp.AI;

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
        return services;
    }
}