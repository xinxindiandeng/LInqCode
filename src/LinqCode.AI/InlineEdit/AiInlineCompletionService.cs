using LinqCode.Abstractions.Ai;
using LinqCode.AI.Providers;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.InlineEdit;

/// <summary>
/// 光标处内联补全：只请求一小段“接着写下去”的文本。
/// </summary>
/// <remarks>
/// 不走 <see cref="IAiAssistant"/> 的工具循环：补全是高频操作，不需要 read_script / run_script
/// 这类往返；直接把光标前后文切成一个窗口发过去，一次请求一条建议。
/// <para>
/// 窗口上限是刻意压小的：模型补全只看“光标附近”，整篇脚本既慢又容易把建议带偏。
/// 若以后要补跨文件符号，先把这里换成语义摘要，而不是无脑放大窗口。
/// </para>
/// </remarks>
public sealed class AiInlineCompletionService : IAiInlineCompletion
{
    /// <summary>光标前文窗口。够覆盖当前方法上下文，又不会把整个脚本塞进提示词。</summary>
    private const int MaxPrefixChars = 4000;

    /// <summary>光标后文窗口。补全要“接得上后面”，但后文太长会诱导模型重写已有代码。</summary>
    private const int MaxSuffixChars = 1000;

    /// <summary>单条建议的硬上限：再长就不是补全，而是让用户去用 AI 助手。</summary>
    private const int MaxCompletionChars = 2000;

    private const string SystemPrompt = """
        You are an inline code completion engine inside a LINQ script editor.
        Continue the code exactly at <cursor/>. Output ONLY the raw text to insert at the cursor:
        no Markdown fences, no comments explaining the suggestion, no repetition of the prefix or suffix.
        Keep the indentation that the inserted text needs. If no useful continuation exists, output nothing.
        """;

    private readonly IAiChatClientProvider _provider;
    private readonly IAiSettingsService _settings;
    private readonly AiModuleOptions _options;

    public AiInlineCompletionService(
        IAiChatClientProvider provider,
        IAiSettingsService settings,
        AiModuleOptions options)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public async Task<string?> CompleteAsync(
        AiInlineCompletionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var profile = _settings.Current.ActiveProfile;
        if (profile is null || request.Script.Length == 0)
        {
            return null;
        }

        var offset = Math.Clamp(request.CaretOffset, 0, request.Script.Length);
        var (prefix, suffix) = Window(
            request.Script,
            offset,
            MaxPrefixChars,
            MaxSuffixChars);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(profile.RequestTimeoutSeconds > 0
            ? TimeSpan.FromSeconds(profile.RequestTimeoutSeconds)
            : _options.RequestTimeout);

        try
        {
            var client = await _provider.GetAsync(timeout.Token).ConfigureAwait(false);
            var messages = new List<ChatMessage>
            {
                new(ChatRole.System, SystemPrompt),
                new(
                    ChatRole.User,
                    $"<prefix>\n{prefix}\n</prefix>\n<cursor/>\n<suffix>\n{suffix}\n</suffix>"),
            };
            var response = await client.GetResponseAsync(
                messages,
                new ChatOptions
                {
                    ModelId = profile.Model,
                    MaxOutputTokens = 256,
                    Temperature = 0.1f,
                },
                timeout.Token).ConfigureAwait(false);
            return Normalize(response.Text);
        }
        catch (Exception)
        {
            // 补全失败不能打断输入：超时、未配置密钥、网络错误一律按“没有建议”处理。
            // ponytail: 静默吞异常是补全的取舍；要排障请走 AI 助手面板，那里有完整错误码。
            return null;
        }
    }

    /// <summary>把脚本切成“光标前 / 光标后”两个窗口，偏移越界时按边界夹紧。</summary>
    internal static (string Prefix, string Suffix) Window(
        string script,
        int offset,
        int maxPrefix,
        int maxSuffix)
    {
        var caret = Math.Clamp(offset, 0, script.Length);
        var start = Math.Max(0, caret - Math.Max(0, maxPrefix));
        var end = Math.Min(script.Length, caret + Math.Max(0, maxSuffix));
        return (script[start..caret], script[caret..end]);
    }

    /// <summary>清洗模型输出：去围栏、去尾部空白、限长；空建议返回 null。</summary>
    internal static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var text = raw.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = text.IndexOf('\n');
            if (firstNewline >= 0)
            {
                text = text[(firstNewline + 1)..];
            }

            if (text.EndsWith("```", StringComparison.Ordinal))
            {
                text = text[..^3];
            }

            text = text.Trim('\n').TrimEnd();
        }

        if (text.Length > MaxCompletionChars)
        {
            text = text[..MaxCompletionChars];
        }

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
