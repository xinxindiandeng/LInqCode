using Lp.Arc.Services.Mvvm;

namespace Lp.Arc.Services.Documents;

/// <summary>
/// 壳层开关：编辑器换行、热重载、深色。所有文档共用同一份，状态栏一改，全部面板跟着变。
/// </summary>
/// <remarks>
/// 为什么不做成每个文档自己的属性：这三个开关在 WPF 版里就是窗口级的
/// （状态栏右下角那排），按文档存会让「切个标签换行就没了」这种怪事出现。
/// 放进服务层是因为它们是纯状态、没有界面类型，离屏验收与单测可以直接断言。
/// </remarks>
public sealed class ArcShellSettings : ObservableObject
{
    private bool _wordWrap;
    private bool _hotReload;
    private bool _isDarkTheme;
    private bool _isExplorerVisible = true;
    private bool _isResultsVisible = true;
    private double _fontSize = 13;

    public bool WordWrap
    {
        get => _wordWrap;
        set => SetProperty(ref _wordWrap, value);
    }

    /// <summary>
    /// 热重载开关。当前前端没有接入热重载执行器，开关只是先把状态留住——
    /// 接上之后再让它在保存时触发重跑，界面不用改。
    /// </summary>
    public bool HotReload
    {
        get => _hotReload;
        set => SetProperty(ref _hotReload, value);
    }

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set => SetProperty(ref _isDarkTheme, value);
    }

    /// <summary>左侧资源管理器是否显示（WPF 的「视图 → 资源管理器」）。</summary>
    public bool IsExplorerVisible
    {
        get => _isExplorerVisible;
        set => SetProperty(ref _isExplorerVisible, value);
    }

    /// <summary>文档下方的结果面板是否显示（WPF 的「视图 → 结果面板」，Ctrl+R）。</summary>
    public bool IsResultsVisible
    {
        get => _isResultsVisible;
        set => SetProperty(ref _isResultsVisible, value);
    }

    /// <summary>编辑器字号；视图菜单的增大/减小/重置与设置文件共用这一份。</summary>
    public double FontSize
    {
        get => _fontSize;
        set => SetProperty(ref _fontSize, Math.Clamp(value, 8, 32));
    }
}
