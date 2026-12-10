using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LinqCode.Runtime.NuGet;

/// <summary>
/// 从 <c>NuGet.config</c> 读包源，并把服务索引地址换算成 flat container 地址。
/// </summary>
/// <remarks>
/// 【为什么必须读】配置文件里写的 <c>packageSources</c> 曾经是死配置：三个组合根都直接
/// <c>new NuGetRestorer(cache)</c> 走默认的 api.nuget.org —— 本机网络把这个域名透明重定向到
/// 镜像之后，用户配的镜像源完全没被用上，出问题时看配置也看不出所以然。
/// <para>
/// 【为什么不用 NuGet 客户端库】只用到「读几个 add 节点」这一件事，为此引 NuGet.Protocol
/// 会把一整套依赖带进脚本运行时；配置格式本身是稳定的，手写解析足够。
/// </para>
/// <para>
/// 【不支持什么】本地目录源（file:// 或裸路径）在这里不参与：脚本还原只需要 HTTP 源，
/// 支持目录源要另外实现「按 nupkg 文件名扫描」，不属于当前范围。
/// </para>
/// </remarks>
public static class NuGetConfigSources
{
    /// <summary>配置文件候选名（Windows 不区分大小写，Linux 区分，两个都试）。</summary>
    private static readonly string[] FileNames = ["NuGet.config", "nuget.config"];

    /// <summary>向上找配置文件的层数上限：超过这个深度说明是在系统目录里跑，不该再看。</summary>
    private const int MaxDepth = 8;

    /// <summary>读配置里的包源；没有配置文件或配置为空时返回空列表（调用方用默认源）。</summary>
    /// <param name="startDirectory">从哪里开始向上找；<see langword="null"/> 用程序目录。</param>
    public static IReadOnlyList<Uri> Load(string? startDirectory = null) =>
        FindConfig(startDirectory ?? AppContext.BaseDirectory) is { } path ? Parse(path) : [];

    /// <summary>解析指定的配置文件。</summary>
    /// <param name="path">配置文件路径。</param>
    public static IReadOnlyList<Uri> Parse(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        XDocument document;
        try
        {
            document = XDocument.Load(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            // 配置文件坏掉不该让整个查询失败：退回默认源，行为与「没有配置」一致。
            return [];
        }

        if (document.Root?.Element("packageSources") is not { } sources)
        {
            return [];
        }

        var disabled = ReadDisabled(document.Root);
        var result = new List<Uri>();
        foreach (var node in sources.Elements())
        {
            if (node.Name.LocalName == "clear")
            {
                // NuGet 的语义是「清掉继承来的源」。这里每个文件独立解析、不做父子合并，
                // 因此 <clear/> 在文件里出现的位置就是它生效的位置 —— 常见写法（放最前）下两者一致。
                result.Clear();
                continue;
            }

            if (node.Name.LocalName != "add")
            {
                continue;
            }

            var key = (string?)node.Attribute("key");
            if (key is not null && disabled.Contains(key))
            {
                continue;
            }

            if ((string?)node.Attribute("value") is not { } value
                || ToFlatContainer(Expand(value)) is not { } source
                || result.Contains(source))
            {
                continue;
            }

            result.Add(source);
        }

        return result;
    }

    /// <summary>收集 <c>disabledPackageSources</c> 里 value="true" 的键名。</summary>
    private static HashSet<string> ReadDisabled(XElement root)
    {
        var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in root.Element("disabledPackageSources")?.Elements("add") ?? [])
        {
            if (string.Equals((string?)entry.Attribute("value"), "true", StringComparison.OrdinalIgnoreCase)
                && (string?)entry.Attribute("key") is { Length: > 0 } key)
            {
                disabled.Add(key);
            }
        }

        return disabled;
    }

    /// <summary>
    /// 服务索引地址 → flat container 地址；不认识的形状按「以 / 结尾的根」处理。
    /// </summary>
    /// <remarks>
    /// 配置里写的是 <c>.../v3/index.json</c>（服务索引），而下载包要用 <c>.../v3-flatcontainer/</c>。
    /// 这一步不能省：直接拿 index.json 拼包路径会得到 404，且错误信息只说「下载失败」。
    /// </remarks>
    private static Uri? ToFlatContainer(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var text = uri.AbsoluteUri;
        if (text.EndsWith("/v3/index.json", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(text[..^"/v3/index.json".Length] + "/v3-flatcontainer/");
        }

        if (text.EndsWith("/index.json", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(text[..^"index.json".Length] + "v3-flatcontainer/");
        }

        return text.EndsWith('/') ? uri : new Uri(text + "/");
    }

    /// <summary>展开 <c>%APPDATA%</c> 这类环境变量引用；展开不出来时保留原文。</summary>
    private static string Expand(string value) =>
        Regex.Replace(
            value,
            "%([^%]+)%",
            match => Environment.GetEnvironmentVariable(match.Groups[1].Value) ?? match.Value);

    private static string? FindConfig(string startDirectory)
    {
        var directory = new DirectoryInfo(startDirectory);
        for (var depth = 0; directory is not null && depth < MaxDepth; depth++, directory = directory.Parent)
        {
            foreach (var file in EnumerateConfigs(directory))
            {
                return file;
            }
        }

        return null;
    }

    private static IEnumerable<string> EnumerateConfigs(DirectoryInfo directory)
    {
        IEnumerable<FileInfo> files;
        try
        {
            files = directory.EnumerateFiles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            yield break;
        }

        foreach (var file in files)
        {
            if (FileNames.Contains(file.Name, StringComparer.OrdinalIgnoreCase))
            {
                yield return file.FullName;
            }
        }
    }
}
