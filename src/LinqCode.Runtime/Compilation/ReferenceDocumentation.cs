using System.Collections.Concurrent;
using System.Globalization;
using LinqCode.Abstractions.Execution;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Compilation;

/// <summary>
/// 给元数据引用挂上 XML 文档注释，让悬停能回答"这个类是干什么的"。
/// </summary>
/// <remarks>
/// 【为什么必须显式挂】<c>MetadataReference.CreateFromFile(path)</c> 默认只带元数据，不带注释。
/// 于是 <c>ISymbol.GetDocumentationCommentXml()</c> 一律返回空，悬停里就只剩一行签名——
/// 看起来像"文档功能没做"，其实是引用里根本没有文档可读。dnSpy / VS 的悬停之所以有解释，
/// 是因为它们给引用配了 <see cref="DocumentationProvider"/>。
/// <para>
/// 【两份文档来源】①同目录同名 <c>.xml</c>：NuGet 包、项目输出、引用包（ref pack）都是这个布局；
/// ②运行时目录（<c>shared/Microsoft.NETCore.App</c>）**不带** xml，只能按文件名去装机自带的引用包里借，
/// 所以还要一张"程序集名 → xml"的索引。少了 ②，宿主运行时引用下的 <c>System.String</c> 依然没解释。
/// </para>
/// </remarks>
internal static class ReferenceDocumentation
{
    /// <summary>实现程序集 → 引用程序集里承载同名 API 的那个（引用包的公开面在 System.Runtime 等处）。</summary>
    private static readonly Dictionary<string, string> ImplementationAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["System.Private.CoreLib"] = "System.Runtime",
        ["System.Private.Uri"] = "System.Runtime",
        ["System.Private.Xml"] = "System.Xml.ReaderWriter",
        ["System.Private.Xml.Linq"] = "System.Xml.XDocument",
        ["System.Private.DataContractSerialization"] = "System.Runtime.Serialization.Primitives",
    };

    private static readonly string[] PackFamilies =
    [
        "Microsoft.NETCore.App.Ref",
        "Microsoft.WindowsDesktop.App.Ref",
        "Microsoft.AspNetCore.App.Ref",
        "NETStandard.Library.Ref",
    ];

    private static readonly ConcurrentDictionary<string, DocumentationProvider?> Providers =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly Lazy<IReadOnlyDictionary<string, string>> PackIndex =
        new(BuildPackIndex, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>取某个程序集的文档提供者；没有对应 xml 时返回 null（悬停只显示签名）。</summary>
    public static DocumentationProvider? For(string assemblyPath)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            return null;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(assemblyPath);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }

        return Providers.GetOrAdd(fullPath, static path => Create(path));
    }

    private static DocumentationProvider? Create(string assemblyPath)
    {
        var xml = SiblingDocumentation(assemblyPath)
            ?? PackDocumentation(Path.GetFileNameWithoutExtension(assemblyPath));
        if (xml is null)
        {
            return null;
        }

        try
        {
            return XmlDocumentationProvider.CreateFromFile(xml);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>同目录同名 <c>.xml</c>。</summary>
    private static string? SiblingDocumentation(string assemblyPath)
    {
        var xml = Path.ChangeExtension(assemblyPath, ".xml");
        return File.Exists(xml) ? xml : null;
    }

    /// <summary>按程序集简名去引用包索引里找（运行时目录没有 xml 时走这条路）。</summary>
    private static string? PackDocumentation(string simpleName)
    {
        var index = PackIndex.Value;
        if (index.TryGetValue(simpleName, out var xml))
        {
            return xml;
        }

        return ImplementationAliases.TryGetValue(simpleName, out var referenceName)
               && index.TryGetValue(referenceName, out var aliasXml)
            ? aliasXml
            : null;
    }

    /// <summary>
    /// 建"程序集简名 → xml 路径"索引：每族引用包只取一个版本（优先本机宿主版本，否则最高版本）。
    /// </summary>
    /// <remarks>
    /// 不建全版本索引：同一族里 8.0 与 10.0 的同名 xml 描述不同 API 面，混着用会让悬停偶尔说出
    /// 一个"这个版本根本没有的成员"。取宿主版本，是因为 Auto 模式下的运行时引用就来自宿主运行时。
    /// </remarks>
    private static IReadOnlyDictionary<string, string> BuildPackIndex()
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var packRoot = Path.Combine(RuntimeInventory.DotnetRoot(), "packs");
        if (!Directory.Exists(packRoot))
        {
            return index;
        }

        var host = Environment.Version;
        var preferred = string.Create(CultureInfo.InvariantCulture, $"{host.Major}.{host.Minor}");

        foreach (var family in PackFamilies)
        {
            var directory = PickReferenceDirectory(Path.Combine(packRoot, family), preferred);
            if (directory is null)
            {
                continue;
            }

            foreach (var xml in Directory.EnumerateFiles(directory, "*.xml"))
            {
                var name = Path.GetFileNameWithoutExtension(xml);
                // 先到先得：NETCore 在前，WindowsDesktop / AspNetCore 不会覆盖同名条目。
                index.TryAdd(name, xml);
            }
        }

        return index;
    }

    private static string? PickReferenceDirectory(string familyRoot, string preferredVersion)
    {
        if (!Directory.Exists(familyRoot))
        {
            return null;
        }

        IEnumerable<string> versionDirectories;
        try
        {
            versionDirectories = Directory.EnumerateDirectories(familyRoot);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        var candidates = versionDirectories
            .Select(path => (Path: path, Version: ParseVersion(Path.GetFileName(path))))
            .Where(item => item.Version is not null)
            .ToArray();

        var chosen = candidates.FirstOrDefault(item => IsPreferred(item.Version!, preferredVersion)).Path
            ?? candidates.OrderByDescending(item => item.Version).Select(item => item.Path).FirstOrDefault();
        if (chosen is null)
        {
            return null;
        }

        var refRoot = Path.Combine(chosen, "ref");
        if (!Directory.Exists(refRoot))
        {
            return null;
        }

        return Directory.EnumerateDirectories(refRoot)
            .FirstOrDefault(path => Directory.EnumerateFiles(path, "*.dll").Any());
    }

    private static bool IsPreferred(Version version, string preferred) =>
        string.Equals(
            string.Create(CultureInfo.InvariantCulture, $"{version.Major}.{version.Minor}"),
            preferred,
            StringComparison.Ordinal);

    private static Version? ParseVersion(string text) => Version.TryParse(text, out var version) ? version : null;
}
