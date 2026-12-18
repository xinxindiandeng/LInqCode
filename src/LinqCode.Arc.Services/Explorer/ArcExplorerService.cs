using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Core.Queries;
using LinqCode.Platform.Abstractions;

namespace LinqCode.Arc.Services.Explorer;

/// <summary>「我的脚本」里的一项。只有只读信息，路径由界面用来回填标签名。</summary>
public sealed record ExploredScript(string Name, string Path);

/// <summary>示例文件：名称、所在分类、代码与语言；<see cref="FilePath"/> 用于按磁盘文件打开。</summary>
public sealed record ArcSample(
    string Name,
    string Description,
    string Code,
    string? Language = null,
    string? FilePath = null);

/// <summary>示例树节点：分类目录或示例文件。界面按 <see cref="IsFolder"/> 决定图标。</summary>
public sealed class ArcSampleNode : ObservableObject
{
    private bool _isExpanded;

    public ArcSampleNode(string name, bool isFolder, ArcSample? sample = null)
    {
        Name = name;
        IsFolder = isFolder;
        Sample = sample;
    }

    public string Name { get; }

    public bool IsFolder { get; }

    public bool IsFile => !IsFolder;

    /// <summary>与 WPF 的 ExplorerNode 同一套配色：.linq 绿、.cs 蓝、.sql 橙。</summary>
    public bool IsLinqFile => IsFile && ExtensionIs(".linq");

    public bool IsCodeFile => IsFile && (ExtensionIs(".cs") || ExtensionIs(".csx"));

    public bool IsSqlFile => IsFile && ExtensionIs(".sql");

    public bool IsOtherFile => IsFile && !IsLinqFile && !IsCodeFile && !IsSqlFile;

    public ArcSample? Sample { get; }

    public ObservableCollection<ArcSampleNode> Children { get; } = new();

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    private bool ExtensionIs(string extension) =>
        Sample?.FilePath is { } path
        && string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 左侧资源管理器的数据来源：我的脚本 + 与 WPF 共用的示例库目录。
/// </summary>
/// <remarks>
/// 示例直接扫描安装目录下的 <c>samples</c>，目录结构与 WPF 版一致：
/// 分类目录 → 子目录 → <c>.linq</c>/<c>.cs</c> 文件，<c>plugins</c> 是插件构建产物不进入示例树。
/// 脚本目录走 <see cref="IAppPaths"/>，不写死 <c>%LOCALAPPDATA%</c>——那正是跨平台前端的死法。
/// </remarks>
public sealed class ArcExplorerService : ObservableObject
{
    private const int MaxSampleBytes = 256 * 1024;
    private readonly IAppPaths _paths;
    private string _statusText = string.Empty;

    public ArcExplorerService(IAppPaths paths)
        : this(paths, Path.Combine(AppContext.BaseDirectory, "samples"))
    {
    }

    public ArcExplorerService(IAppPaths paths, string samplesRoot)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(samplesRoot);
        _paths = paths;

        ScriptsRoot = Path.Combine(paths.LocalAppData, "arc", "scripts");
        SamplesRoot = samplesRoot;
        SampleNodes = BuildSamples(samplesRoot, out var samples);
        Samples = samples;
    }

    /// <summary>脚本目录：第一次列目录时按需创建，不在构造期动磁盘。</summary>
    public string ScriptsRoot { get; }

    /// <summary>示例库根目录；与 WPF 版相同，取安装目录下的 <c>samples</c>。</summary>
    public string SamplesRoot { get; }

    public ObservableCollection<ExploredScript> Scripts { get; } = new();

    /// <summary>示例树（根节点 + 分类目录 + 文件），供左侧资源管理器直接绑定。</summary>
    public IReadOnlyList<ArcSampleNode> SampleNodes { get; }

    /// <summary>扁平示例列表，供 AI 检索；界面不直接使用。</summary>
    public IReadOnlyList<ArcSample> Samples { get; }

    public bool HasScripts => Scripts.Count > 0;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>重新扫描脚本目录。目录不存在就建一个空的，让用户看得见「脚本放这里」。</summary>
    public void Reload()
    {
        Scripts.Clear();
        try
        {
            Directory.CreateDirectory(ScriptsRoot);
            foreach (var path in Directory
                         .EnumerateFiles(ScriptsRoot, "*.linq", SearchOption.TopDirectoryOnly)
                         .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                Scripts.Add(new ExploredScript(Path.GetFileName(path), path));
            }

            StatusText = Scripts.Count == 0
                ? Loc("Explorer.ScriptsEmpty", "脚本目录为空")
                : Format("Explorer.ScriptsCount", $"{Scripts.Count} 个脚本", Scripts.Count.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = Format("Explorer.ScriptsUnreadable", $"脚本目录不可读：{ex.Message}", ex.Message);
        }

        RaisePropertyChanged(nameof(HasScripts));
    }

    /// <summary>读一个脚本的内容；读不出来返回 null（界面据此提示，而不是开一个空标签）。</summary>
    public string? ReadScript(ExploredScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        try
        {
            return File.ReadAllText(script.Path);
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

    /// <summary>脚本目录（供「打开文件夹」用；界面自己决定用谁的壳去打开）。</summary>
    public string EnsureScriptsRoot()
    {
        Directory.CreateDirectory(ScriptsRoot);
        return ScriptsRoot;
    }

    private static IReadOnlyList<ArcSampleNode> BuildSamples(
        string samplesRoot,
        out IReadOnlyList<ArcSample> samples)
    {
        var root = new ArcSampleNode(Loc("Explorer.Samples", "示例"), isFolder: true) { IsExpanded = true };
        var flat = new List<ArcSample>();
        if (Directory.Exists(samplesRoot))
        {
            AddSampleEntries(root, samplesRoot, samplesRoot, flat);
        }

        if (root.Children.Count == 0)
        {
            root.Children.Add(new ArcSampleNode(Loc("Explorer.SamplesEmpty", "示例目录为空"), isFolder: false));
        }

        samples = flat;
        return [root];
    }

    private static void AddSampleEntries(
        ArcSampleNode parent,
        string directory,
        string samplesRoot,
        List<ArcSample> samples)
    {
        try
        {
            foreach (var subdirectory in Directory.EnumerateDirectories(directory))
            {
                if (string.Equals(
                        Path.GetFileName(subdirectory),
                        "plugins",
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var folder = new ArcSampleNode(Path.GetFileName(subdirectory), isFolder: true);
                AddSampleEntries(folder, subdirectory, samplesRoot, samples);
                if (folder.Children.Count > 0)
                {
                    parent.Children.Add(folder);
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        try
        {
            foreach (var path in Directory
                         .EnumerateFiles(directory, "*.linq", SearchOption.TopDirectoryOnly)
                         .Concat(Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly))
                         .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                if (CreateSample(path, samplesRoot) is not { } sample)
                {
                    continue;
                }

                samples.Add(sample);
                parent.Children.Add(new ArcSampleNode(sample.Name, isFolder: false, sample));
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static ArcSample? CreateSample(string path, string samplesRoot)
    {
        try
        {
            if (new FileInfo(path).Length > MaxSampleBytes)
            {
                return null;
            }

            var code = File.ReadAllText(path);
            var directory = Path.GetDirectoryName(path);
            var relative = directory is null ? "." : Path.GetRelativePath(samplesRoot, directory);
            return new ArcSample(
                Path.GetFileNameWithoutExtension(path),
                relative == "." ? Loc("Explorer.BuiltInSample", "内置示例") : relative,
                code,
                DetectLanguage(path, code),
                path);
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

    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;
    private static string Format(string key, string fallback, params string[] args) => ArcLocalizationHub.Current?.Format(key, args) ?? fallback;

    private static string? DetectLanguage(string path, string code)
    {
        if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return "C# Program";
        }

        try
        {
            return QueryKindDetector.Detect(QueryDocument.Parse(code)) switch
            {
                QueryKind.Sql => "SQL",
                QueryKind.Program => "C# Program",
                QueryKind.Expression => "C# Expression",
                QueryKind.Statements => "C# Statement(s)",
                _ => null,
            };
        }
        catch (QueryParseException)
        {
            return null;
        }
    }
}
