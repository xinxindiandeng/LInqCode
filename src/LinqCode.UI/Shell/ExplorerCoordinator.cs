using System.Collections.ObjectModel;
using System.IO;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Localization;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Schema;

namespace LinqCode.UI.Shell;

/// <summary>脚本浏览器需要的主视图能力。</summary>
internal interface IExplorerHost
{
    ObservableCollection<ExplorerNode> ExplorerRoots { get; }

    ObservableCollection<RecentFileMenuItem> RecentFiles { get; }

    void NotifyExplorerChanged();

    void OpenFile(string path);
}

internal sealed record ExplorerServices(
    IQueryFileService Files,
    string SamplesDirectory,
    ILocalizer Localizer);

/// <summary>左侧“我的脚本/示例库”树的构建与切换。</summary>
internal sealed class ExplorerCoordinator
{
    private readonly IExplorerHost _host;
    private readonly ExplorerServices _services;

    public ExplorerCoordinator(IExplorerHost host, ExplorerServices services)
    {
        _host = host;
        _services = services;
    }

    public ExplorerNode? MyQueriesRoot { get; private set; }

    public ExplorerNode? SamplesRoot { get; private set; }

    public ExplorerNode? Root => ShowSamples ? SamplesRoot : MyQueriesRoot;

    public bool ShowSamples { get; private set; }

    public void Refresh()
    {
        var roots = _host.ExplorerRoots;
        roots.Clear();

        // 仓库 samples 与输出目录 samples 各有一份同名示例，最近列表里会出现两条；
        // “我的脚本”按文件名只保留最近的一条，避免看起来像重复记录。
        var recentFiles = _services.Files.LoadRecentFiles()
            .Select(path => Path.GetFullPath(path))
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .Take(20)
            .ToArray();

        MyQueriesRoot = BuildMyQueries(recentFiles);
        SamplesRoot = BuildSamples();
        FillRecentFiles(recentFiles);

        roots.Clear();
        if (Root is { } current)
        {
            roots.Add(current);
        }

        _host.NotifyExplorerChanged();
    }

    public void SetMode(bool samples)
    {
        if (ShowSamples == samples)
        {
            return;
        }

        ShowSamples = samples;
        _host.ExplorerRoots.Clear();
        if (Root is { } current)
        {
            _host.ExplorerRoots.Add(current);
        }

        _host.NotifyExplorerChanged();
    }

    private ExplorerNode BuildMyQueries(IReadOnlyList<string> recentFiles)
    {
        var root = new ExplorerNode(_services.Localizer["Explorer.MyScripts"], isFolder: true) { IsExpanded = true };
        foreach (var path in recentFiles)
        {
            root.Children.Add(new ExplorerNode(Path.GetFileName(path), path));
        }

        if (root.Children.Count == 0)
        {
            root.Children.Add(new ExplorerNode(_services.Localizer["Explorer.EmptyFolder"]));
        }

        return root;
    }

    private ExplorerNode BuildSamples()
    {
        var root = new ExplorerNode(_services.Localizer["Explorer.Samples"], isFolder: true) { IsExpanded = true };
        if (Directory.Exists(_services.SamplesDirectory))
        {
            // 示例库按分类目录组织；plugins 目录是插件构建产物，不能混进示例树。
            AddSampleEntries(root, _services.SamplesDirectory);
        }

        if (root.Children.Count == 0)
        {
            root.Children.Add(new ExplorerNode(_services.Localizer["Explorer.EmptyFolder"]));
        }

        return root;
    }

    private static void AddSampleEntries(ExplorerNode parent, string directory)
    {
        foreach (var subdirectory in Directory.EnumerateDirectories(directory)
                     .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(Path.GetFileName(subdirectory), "plugins", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var folder = new ExplorerNode(Path.GetFileName(subdirectory), subdirectory, isFolder: true);
            AddSampleEntries(folder, subdirectory);
            if (folder.Children.Count > 0)
            {
                parent.Children.Add(folder);
            }
        }

        // 单文件 .cs（File-Based App）同样算示例。
        foreach (var path in Directory.EnumerateFiles(directory, "*.linq", SearchOption.TopDirectoryOnly)
                     .Concat(Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly))
                     .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            parent.Children.Add(new ExplorerNode(Path.GetFileNameWithoutExtension(path), path));
        }
    }

    /// <summary>“文件 → 最近打开”与脚本浏览器共用同一份最近列表，避免两处显示不一致。</summary>
    private void FillRecentFiles(IReadOnlyList<string> recentFiles)
    {
        _host.RecentFiles.Clear();
        foreach (var path in recentFiles.Take(10))
        {
            _host.RecentFiles.Add(new RecentFileMenuItem(
                Path.GetFileName(path),
                new RelayCommand(() => _host.OpenFile(path))));
        }
    }
}
