using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Plugins;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;
using LinqCode.Core.Tools;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Commands;
using LinqCode.UI.Debugging;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Editor;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Schema;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Shell;

public partial class MainViewModel
{
    public ObservableCollection<QueryTabViewModel> Tabs { get; } = new();

    public ObservableCollection<ExplorerNode> ExplorerRoots { get; } = new();

    public ExplorerNode? MyQueriesRoot => _explorer.MyQueriesRoot;

    public ExplorerNode? SamplesRoot => _explorer.SamplesRoot;

    public ExplorerNode? ExplorerRoot => _explorer.Root;

    public IReadOnlyList<ExplorerNode> ExplorerItems =>
        ExplorerRoot is { } root ? [root] : [];

    public bool ShowSamples => _explorer.ShowSamples;

    public bool IsMyScripts => !_explorer.ShowSamples;

    public bool IsSamples => _explorer.ShowSamples;

    /// <summary>左侧脚本浏览器是否可见；隐藏时列宽归零，编辑区获得全部空间。</summary>
    public bool IsExplorerVisible
    {
        get => _isExplorerVisible;
        set
        {
            if (SetProperty(ref _isExplorerVisible, value))
            {
                OnPropertyChanged(nameof(ExplorerColumnWidth));
                OnPropertyChanged(nameof(ExplorerMenuText));
                PersistAppearance();
            }
        }
    }

    /// <summary>侧栏宽度由 GridSplitter 双向更新；隐藏时列宽归零但保留用户拖出的宽度。</summary>
    public GridLength ExplorerColumnWidth
    {
        get => new(IsExplorerVisible ? _explorerWidth : 0);
        set
        {
            if (!IsExplorerVisible || value.IsAuto || value.IsStar || value.Value <= 0)
            {
                return;
            }

            var width = Math.Clamp(value.Value, 220, 560);
            if (Math.Abs(width - _explorerWidth) > 0.5)
            {
                _explorerWidth = width;
                OnPropertyChanged();
            }
        }
    }

    public string ExplorerMenuText =>
        IsExplorerVisible ? _localizer["Menu.View.HideExplorer"] : _localizer["Menu.View.ShowExplorer"];

    public ObservableCollection<RecentFileMenuItem> RecentFiles { get; } = new();

    public bool HasRecentFiles => RecentFiles.Count > 0;

    void IShellCommandHost.SetExplorerMode(bool samples) => _explorer.SetMode(samples);

    ObservableCollection<ExplorerNode> IExplorerHost.ExplorerRoots => ExplorerRoots;

    ObservableCollection<RecentFileMenuItem> IExplorerHost.RecentFiles => RecentFiles;

    void IExplorerHost.NotifyExplorerChanged()
    {
        OnPropertyChanged(nameof(MyQueriesRoot));
        OnPropertyChanged(nameof(SamplesRoot));
        OnPropertyChanged(nameof(ExplorerRoot));
        OnPropertyChanged(nameof(ExplorerItems));
        OnPropertyChanged(nameof(ShowSamples));
        OnPropertyChanged(nameof(IsMyScripts));
        OnPropertyChanged(nameof(IsSamples));
        OnPropertyChanged(nameof(HasRecentFiles));
    }

    void IExplorerHost.OpenFile(string path) => OpenFile(path);

}
