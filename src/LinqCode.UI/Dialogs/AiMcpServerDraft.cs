using LinqCode.Abstractions.Ai;
using LinqCode.Localization;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// MCP 服务器编辑草稿：把「表单文本」与「配置记录」隔开，转换和即时校验都不依赖 WPF。
/// </summary>
/// <remarks>
/// 参数用「一行一个」而不是命令行字符串：拆分命令行需要在 UI 里复刻引号/转义规则，
/// 一旦与子进程实际收到的 argv 不一致，用户会看到「保存成功但启动参数是错的」。
/// </remarks>
public sealed class AiMcpServerDraft
{
    private const int MaxIdChars = 32;

    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Transport { get; set; } = AiMcpTransport.Stdio;

    public string Command { get; set; } = string.Empty;

    public string ArgumentsText { get; set; } = string.Empty;

    public string WorkingDirectory { get; set; } = string.Empty;

    public string Endpoint { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public bool IsStdio =>
        string.Equals(Transport.Trim(), AiMcpTransport.Stdio, StringComparison.OrdinalIgnoreCase);

    public static AiMcpServerDraft From(AiMcpServerConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new AiMcpServerDraft
        {
            Id = config.Id,
            Name = config.Name,
            Transport = config.Transport,
            Command = config.Command,
            ArgumentsText = string.Join(Environment.NewLine, config.Arguments),
            WorkingDirectory = config.WorkingDirectory,
            Endpoint = config.Endpoint,
            Enabled = config.Enabled,
        };
    }

    /// <summary>把多行参数文本拆成 argv；空行忽略，前后空白去掉。</summary>
    public static IReadOnlyList<string> SplitArguments(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var result = new List<string>();
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var value = raw.Trim();
            if (value.Length > 0)
            {
                result.Add(value);
            }
        }

        return result;
    }

    /// <summary>表单级校验：只拦「明显没填完」，地址安全策略仍由 MCP 配置层负责。</summary>
    public string? Validate(ILocalizer? localizer = null)
    {
        var loc = localizer ?? LocalizationHub.Current;
        var name = Name.Trim();
        if (name.Length == 0)
        {
            return loc?["Dialog.AI.Mcp.Validation.NameRequired"] ?? "请填写服务器名称。";
        }

        // 先严格校验传输方式：只把「不是 http 就当 stdio」会放过 "pipe" 这种拼错的值。
        var transport = Transport.Trim().ToLowerInvariant();
        if (transport is not (AiMcpTransport.Stdio or AiMcpTransport.Http))
        {
            return loc?.Format("Dialog.AI.Mcp.Validation.UnsupportedTransport", Transport)
                ?? "不支持的传输方式：" + Transport;
        }

        if (IsStdio)
        {
            if (Command.Trim().Length == 0)
            {
                return loc?["Dialog.AI.Mcp.Validation.CommandRequired"] ?? "stdio 服务器必须填写启动命令。";
            }

            if (Command.IndexOfAny(['\0', '\r', '\n']) >= 0)
            {
                return loc?["Dialog.AI.Mcp.Validation.CommandNoNewline"] ?? "启动命令不能包含换行。";
            }
        }
        else
        {
            var endpoint = Endpoint.Trim();
            if (endpoint.Length == 0)
            {
                return loc?["Dialog.AI.Mcp.Validation.EndpointRequired"] ?? "HTTP 服务器必须填写端点地址。";
            }

            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return loc?["Dialog.AI.Mcp.Validation.EndpointInvalid"] ?? "端点必须是 http 或 https 绝对地址。";
            }
        }

        var id = Id.Trim();
        if (id.Length > 0 && !IsValidId(id))
        {
            return loc?["Dialog.AI.Mcp.Validation.InvalidId"]
                ?? "服务器 ID 只能包含字母、数字、短横线和下划线，且不超过 32 个字符。";
        }

        return null;
    }

    public static bool IsValidId(string id) =>
        id.Length is > 0 and <= MaxIdChars &&
        char.IsAsciiLetterOrDigit(id[0]) &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    /// <summary>生成配置记录；调用前应先通过 <see cref="Validate"/>。</summary>
    public AiMcpServerConfig ToConfig()
    {
        var name = Name.Trim();
        var id = Id.Trim();
        return IsStdio
            ? new AiMcpServerConfig(
                id,
                name,
                AiMcpTransport.Stdio,
                Command.Trim(),
                SplitArguments(ArgumentsText),
                WorkingDirectory.Trim(),
                string.Empty,
                Enabled)
            : new AiMcpServerConfig(
                id,
                name,
                AiMcpTransport.Http,
                string.Empty,
                [],
                string.Empty,
                Endpoint.Trim(),
                Enabled);
    }

    /// <summary>保存前的列表替换：同 ID 覆盖，否则追加；返回新列表而不是就地改，便于失败回滚。</summary>
    public static IReadOnlyList<AiMcpServerConfig> Upsert(
        IReadOnlyList<AiMcpServerConfig> servers,
        AiMcpServerConfig updated,
        string? replacingId = null)
    {
        ArgumentNullException.ThrowIfNull(servers);
        ArgumentNullException.ThrowIfNull(updated);

        var key = string.IsNullOrEmpty(replacingId) ? updated.Id : replacingId;
        var result = new List<AiMcpServerConfig>(servers.Count + 1);
        var replaced = false;
        foreach (var server in servers)
        {
            if (!replaced &&
                !string.IsNullOrEmpty(key) &&
                string.Equals(server.Id, key, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(updated);
                replaced = true;
                continue;
            }

            result.Add(server);
        }

        if (!replaced)
        {
            result.Add(updated);
        }

        return result;
    }
}
