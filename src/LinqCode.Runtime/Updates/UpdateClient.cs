using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using LinqCode.Abstractions.Net;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

/// <summary>更新客户端配置；来自程序目录旁的可选 <c>updates.json</c>。</summary>
/// <param name="ManifestUrl">清单地址（必须是 https）；为空且未配置 <paramref name="GitHubRepo"/> 表示更新源未配置。</param>
/// <param name="Channel">通道：stable / beta。</param>
/// <param name="PublicKeyPath">验签公钥 PEM 路径。</param>
/// <param name="InstallRoot">版本目录与指针的根（默认 %LOCALAPPDATA%/LinqCode/updates）。</param>
/// <param name="GitHubRepo">GitHub 仓库坐标 <c>owner/repo</c>；填写后从该仓库最新 Release 的签名清单资产取更新。</param>
public sealed record UpdateOptions(
    string ManifestUrl,
    string Channel,
    string PublicKeyPath,
    string InstallRoot,
    string GitHubRepo = "")
{
    /// <summary>GitHub 仓库坐标的环境变量名；<c>updates.json</c> 里同名字段优先。</summary>
    public const string GitHubRepoVariable = "LINQCODE_GITHUB_REPO";

    /// <summary>内置更新源：未额外配置时直接跟随本仓库的最新正式 Release，用户无需建 updates.json。</summary>
    public const string DefaultGitHubRepo = "xinxindiandeng/LInqCode";

    /// <summary>默认配置：更新源指向内置 GitHub 仓库，公钥随程序分发，版本目录放本地应用数据。</summary>
    public static UpdateOptions Default(string baseDirectory, string? appDataRoot = null) => new(
        ManifestUrl: string.Empty,
        Channel: UpdateManifestReader.StableChannel,
        PublicKeyPath: Path.Combine(baseDirectory, "update-public-key.pem"),
        InstallRoot: Path.Combine(
            appDataRoot ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LinqCode",
            "updates"),
        GitHubRepo: DefaultGitHubRepo);

    /// <summary>
    /// 读取 <c>updates.json</c>；文件缺失或损坏时退回默认配置（并保留原因）。
    /// 未做任何配置时默认跟随 <see cref="DefaultGitHubRepo"/>，开箱即能检查更新。
    /// </summary>
    /// <param name="frontend">清单资产前缀：<c>wpf</c> / <c>arc</c>，两个前端各有一份带签名的清单。</param>
    /// <remarks>
    /// 坐标优先级：<c>updates.json</c> &gt; 环境变量 &gt; 内置仓库。清单地址固定为
    /// <c>https://github.com/{owner}/{repo}/releases/latest/download/manifest-{frontend}-{channel}.json</c>：
    /// GitHub 的 <c>latest/download</c> 永远指向最新正式 Release，客户端无需调用 API，
    /// 也就没有 403 限流；清单本身仍走既有 ECDSA 验签，信任链不变。
    /// GitHub 的 latest 只返回正式版，所以 beta 通道必须显式配置 <c>manifestUrl</c>。
    /// </remarks>
    public static UpdateOptions Load(
        string baseDirectory,
        out string? error,
        string? appDataRoot = null,
        string frontend = "wpf")
    {
        error = null;
        var options = Default(baseDirectory, appDataRoot);
        var path = Path.Combine(baseDirectory, "updates.json");
        string? fileRepo = null;
        if (File.Exists(path))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var root = document.RootElement;
                fileRepo = ReadString(root, "githubRepo");
                options = options with
                {
                    ManifestUrl = ReadString(root, "manifestUrl") ?? options.ManifestUrl,
                    Channel = ReadString(root, "channel") ?? options.Channel,
                    PublicKeyPath = ReadString(root, "publicKeyPath") is { Length: > 0 } key
                        ? Path.GetFullPath(key, baseDirectory)
                        : options.PublicKeyPath,
                    InstallRoot = ReadString(root, "installRoot") is { Length: > 0 } rootDirectory
                        ? Path.GetFullPath(rootDirectory, baseDirectory)
                        : options.InstallRoot,
                    GitHubRepo = fileRepo ?? options.GitHubRepo,
                };
            }
            catch (Exception ex) when (ex is JsonException or IOException or ArgumentException)
            {
                error = $"updates.json 读取失败：{ex.Message}";
                options = Default(baseDirectory, appDataRoot);
            }
        }

        // 坐标优先级：updates.json > 环境变量 > 内置仓库。文件里写了非法坐标就报错，不静默回退。
        var repo = fileRepo ?? Environment.GetEnvironmentVariable(GitHubRepoVariable) ?? options.GitHubRepo;
        repo = (repo ?? string.Empty).Trim();
        if (repo.Length > 0 && !IsValidRepo(repo))
        {
            error = $"githubRepo 必须是 owner/repo 格式：{repo}";
            repo = string.Empty;
        }

        options = options with { GitHubRepo = repo };
        if (string.IsNullOrWhiteSpace(options.ManifestUrl) && repo.Length > 0)
        {
            if (string.Equals(options.Channel, UpdateManifestReader.StableChannel, StringComparison.OrdinalIgnoreCase))
            {
                options = options with
                {
                    ManifestUrl = $"https://github.com/{repo}/releases/latest/download/manifest-{frontend}-{options.Channel}.json",
                };
            }
            else
            {
                error = $"GitHub 更新源只跟随 stable 通道；{options.Channel} 通道需显式配置 manifestUrl。";
            }
        }

        return options;
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    /// <summary>只接受两段 <c>owner/repo</c>，字符集收窄到 GitHub 允许的范围，避免拼出意外地址。</summary>
    private static bool IsValidRepo(string repo)
    {
        var parts = repo.Split('/');
        if (parts.Length != 2)
        {
            return false;
        }

        foreach (var part in parts)
        {
            if (part.Length == 0 || part is "." or "..")
            {
                return false;
            }

            foreach (var c in part)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.'))
                {
                    return false;
                }
            }
        }

        return true;
    }
}

/// <summary>
/// 检查 → 下载 → 验哈希 → 解压暂存。网络地址逐跳校验，拒绝非公网目标（SSRF 防护）。
/// </summary>
public sealed partial class UpdateClient : IUpdateService
{
    private const int MaxRedirects = 5;

    private const long MaxManifestBytes = 1024 * 1024;

    private const long MaxPackageBytes = 400L * 1024 * 1024;

    private readonly UpdateOptions _options;
    private readonly string _currentVersion;
    private readonly HttpClient _http;
    private readonly string? _configError;

    public UpdateClient(UpdateOptions options, string? currentVersion = null, HttpClient? http = null, string? configError = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _currentVersion = string.IsNullOrWhiteSpace(currentVersion) ? ResolveVersion() : currentVersion;
        _http = http ?? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromMinutes(5),
        };
        _configError = configError;
    }

    public Task<UpdateCheckReport> CheckAsync(CancellationToken cancellationToken = default) =>
        RunAsync(download: false, cancellationToken);

    public Task<UpdateCheckReport> DownloadAndStageAsync(CancellationToken cancellationToken = default) =>
        RunAsync(download: true, cancellationToken);

    private static UpdateCheckReport Fail(IReadOnlyList<string> steps, UpdateManifest? manifest = null) =>
        new(false, false, false, manifest?.Version ?? string.Empty, manifest?.Notes ?? string.Empty, steps);

    private static string ResolveVersion()
    {
        var informational = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrWhiteSpace(informational) ? "0.0.0" : informational;
    }
}
