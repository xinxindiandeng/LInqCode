namespace LinqCode.AI;

/// <summary>AI 运行参数；密钥只保存引用，明文由 ISecretStore 解析。</summary>
public sealed record AiModuleOptions
{
    public string Endpoint { get; init; } = "https://api.openai.com/v1";

    public string Model { get; init; } = "gpt-4o-mini";

    public string KeyReference { get; init; } = "ai.api-key";

    public string? SystemPrompt { get; init; }

    /// <summary>设置、技能、记忆与会话数据的根目录；默认与 Windows 平台路径一致。</summary>
    public string DataRoot { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LinqCode",
        "ai");

    public int MaxHistoryMessages { get; init; } = 40;

    public int MaxMcpTools { get; init; } = 48;

    public TimeSpan McpConnectTimeout { get; init; } = TimeSpan.FromSeconds(15);

    public int MaxContextChars { get; init; } = 60_000;

    public int MaxToolCalls { get; init; } = 8;

    public int MaxOutputTokens { get; init; } = 2048;

    public int MaxToolResultChars { get; init; } = 20_000;

    public int MaxProposalBytes { get; init; } = 200_000;

    public int MaxMemoryChars { get; init; } = 64 * 1024;

    public int MaxSkillPromptChars { get; init; } = 48 * 1024;

    public int MaxRetries { get; init; } = 2;

    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromMilliseconds(400);

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(120);

    public float? Temperature { get; init; } = 0.2f;
}