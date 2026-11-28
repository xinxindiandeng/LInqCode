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
public sealed class UpdateClient : IUpdateService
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

    private async Task<UpdateCheckReport> RunAsync(bool download, CancellationToken cancellationToken)
    {
        var steps = new List<string>();
        if (_configError is not null)
        {
            steps.Add($"配置：{_configError}");
        }

        if (!Uri.TryCreate(_options.ManifestUrl, UriKind.Absolute, out var manifestUri)
            || manifestUri.Scheme != Uri.UriSchemeHttps)
        {
            steps.Add("配置：更新源不可用（默认跟随 GitHub 仓库；如需覆盖，在 updates.json 配置 manifestUrl/githubRepo 或设置环境变量 LINQCODE_GITHUB_REPO）。");
            return Fail(steps);
        }

        if (!UpdateManifestReader.IsKnownChannel(_options.Channel))
        {
            steps.Add($"配置：未知通道 {_options.Channel}。");
            return Fail(steps);
        }

        UpdateManifest? manifest;
        try
        {
            var json = await GetStringAsync(manifestUri, MaxManifestBytes, cancellationToken).ConfigureAwait(false);
            if (!UpdateManifestReader.TryRead(json, out manifest, out var readError))
            {
                steps.Add($"读取清单：失败，{readError}");
                return Fail(steps);
            }
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            steps.Add($"读取清单：失败，{Describe(ex)}");
            return Fail(steps);
        }

        steps.Add($"读取清单：通过（version={manifest!.Version} channel={manifest.Channel}）");

        if (!File.Exists(_options.PublicKeyPath))
        {
            steps.Add($"验签：失败，找不到更新公钥：{_options.PublicKeyPath}");
            return Fail(steps, manifest);
        }

        var publicKey = await File.ReadAllTextAsync(_options.PublicKeyPath, cancellationToken).ConfigureAwait(false);
        if (!UpdateManifestSignature.TryVerify(manifest, publicKey, out var signatureError))
        {
            steps.Add($"验签：失败，{signatureError}");
            return Fail(steps, manifest);
        }

        steps.Add($"验签：通过（{UpdateManifestSignature.Algorithm}）");

        var decision = UpdateEvaluator.Evaluate(manifest, _currentVersion, _options.Channel);
        steps.Add($"判定：{decision.Availability}，{decision.Message}");

        if (!decision.CanApply)
        {
            return new UpdateCheckReport(true, false, decision.IsMandatory, manifest.Version, manifest.Notes, steps);
        }

        if (!download)
        {
            return new UpdateCheckReport(true, true, decision.IsMandatory, manifest.Version, manifest.Notes, steps);
        }

        try
        {
            if (!Uri.TryCreate(manifest.Url, UriKind.Absolute, out var packageUri)
                || packageUri.Scheme != Uri.UriSchemeHttps)
            {
                steps.Add("下载：失败，安装包地址必须是 https。");
                return Fail(steps, manifest);
            }

            var temp = Path.Combine(Path.GetTempPath(), $"lp-update-{Guid.NewGuid():N}.zip");
            try
            {
                await DownloadToFileAsync(packageUri, temp, MaxPackageBytes, cancellationToken).ConfigureAwait(false);
                steps.Add($"下载：通过（{new FileInfo(temp).Length / 1024} KB）");

                var actual = await UpdatePackageVerifier.ComputeSha256Async(temp, cancellationToken).ConfigureAwait(false);
                if (!UpdatePackageVerifier.Matches(manifest, actual, out var hashError))
                {
                    steps.Add($"哈希：失败，{hashError}");
                    return Fail(steps, manifest);
                }

                steps.Add("哈希：通过");

                var staged = UpdateInstaller.Install(
                    temp,
                    manifest.Version,
                    _options.InstallRoot,
                    previousVersion: _currentVersion,
                    configSourceDirectory: AppContext.BaseDirectory);
                steps.Add($"暂存：通过（{staged}；previous={(UpdateInstaller.ReadPointer(_options.InstallRoot, UpdateInstaller.PreviousPointer) ?? "无")}）");
                return new UpdateCheckReport(true, true, decision.IsMandatory, manifest.Version, manifest.Notes, steps, staged);
            }
            finally
            {
                TryDelete(temp);
            }
        }
        catch (Exception ex) when (IsTransportFailure(ex) || ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            steps.Add($"下载/暂存：失败，{Describe(ex)}");
            return Fail(steps, manifest);
        }
    }

    private static UpdateCheckReport Fail(IReadOnlyList<string> steps, UpdateManifest? manifest = null) =>
        new(false, false, false, manifest?.Version ?? string.Empty, manifest?.Notes ?? string.Empty, steps);

    private async Task<string> GetStringAsync(Uri uri, long maxBytes, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(uri, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException(DescribeStatus(response.StatusCode, "更新清单"));
        }

        if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
        {
            throw new InvalidDataException($"响应体过大（{length} 字节）。");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task DownloadToFileAsync(Uri uri, string path, long maxBytes, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(uri, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException(DescribeStatus(response.StatusCode, "安装包"));
        }

        if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
        {
            throw new InvalidDataException($"安装包过大（{length} 字节）。");
        }

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new InvalidDataException("安装包超过大小上限。");
            }

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>逐跳校验并跟随重定向；只放行 https 与公网地址。</summary>
    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken)
    {
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            await EnsurePublicAsync(uri, cancellationToken).ConfigureAwait(false);

            var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308
                && response.Headers.Location is { } location)
            {
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                response.Dispose();
                continue;
            }

            return response;
        }

        throw new UpdateException("重定向次数过多。");
    }

    private static async Task EnsurePublicAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new UpdateException("更新只允许 https 地址。");
        }

        if (PublicEndpoint.IsBlockedHostName(uri.Host))
        {
            throw new UpdateException("更新地址不允许指向本机或元数据服务。");
        }

        var addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0 || addresses.Any(PublicEndpoint.IsBlockedAddress))
        {
            throw new UpdateException("更新地址解析到非公网地址。");
        }
    }

    /// <summary>把底层异常翻译成一句能看懂的中文，避免把 <c>Response status code</c> 之类的英文原样丢给用户。</summary>
    private static string Describe(Exception exception) => exception switch
    {
        UpdateException => exception.Message,
        HttpRequestException => "网络连接失败，请检查网络或代理设置（HTTPS_PROXY）。",
        TaskCanceledException => "连接超时，请稍后重试。",
        SocketException => "无法解析更新服务器地址，请检查网络或 DNS 设置。",
        JsonException => "更新清单不是有效的 JSON。",
        _ => exception.Message,
    };

    /// <summary>HTTP 非 2xx 的中文说明；<paramref name="what"/> 用来区分清单与安装包。</summary>
    private static string DescribeStatus(HttpStatusCode status, string what) => (int)status switch
    {
        404 => $"服务器返回 404：找不到{what}（可能尚未发布正式版本，或仓库名/通道配置不正确）。",
        401 => $"服务器返回 401：没有权限访问{what}。",
        403 => $"服务器返回 403：访问被拒绝（可能是代理或防火墙拦截，或 GitHub 触发限流）。",
        >= 500 => $"服务器返回 {(int)status}：更新服务器暂时不可用，请稍后重试。",
        _ => $"服务器返回 {(int)status}：无法获取{what}。",
    };

    private static bool IsTransportFailure(Exception exception) =>
        exception is UpdateException or HttpRequestException or TaskCanceledException or SocketException or JsonException;

    private static string ResolveVersion()
    {
        var informational = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrWhiteSpace(informational) ? "0.0.0" : informational;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>更新链路上自己产生的异常：<see cref="Exception.Message"/> 本身就是给用户看的中文。</summary>
internal sealed class UpdateException(string message) : Exception(message);
