using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Documents;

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
    private bool _showLineNumbers = true;
    private int _tabSize = 4;
    private bool _useSpaces = true;
    private double _fontSize = 13;
    private bool _resultsToGrid;
    private bool _autoGenerateHeadings;
    private bool _showStatusBar = true;
    private bool _highlightCurrentLine = true;
    private bool _showWhitespace;
    private bool _indentGuides;
    private bool _autoCloseBrackets = true;
    private string _defaultLanguage = "C# Statement(s)";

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

    /// <summary>结果转数据网格：Dump 的对象按成员名铺成一行横表（WPF 的同名开关）。</summary>
    public bool ResultsToGrid
    {
        get => _resultsToGrid;
        set => SetProperty(ref _resultsToGrid, value);
    }

    /// <summary>自动生成表头：Dump 没写标题时用调用表达式的文本当标题。</summary>
    public bool AutoGenerateHeadings
    {
        get => _autoGenerateHeadings;
        set => SetProperty(ref _autoGenerateHeadings, value);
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

    /// <summary>编辑器是否显示行号；与设置弹窗共用这一份，改一次全部文档跟着变。</summary>
    public bool ShowLineNumbers
    {
        get => _showLineNumbers;
        set => SetProperty(ref _showLineNumbers, value);
    }

    /// <summary>制表符宽度（空格数）；设置弹窗改这里，全部文档的编辑器重排缩进。</summary>
    /// <remarks>夹在 1..8：配置文件可以手改，0 或 500 会让 AvaloniaEdit 的缩进直接算崩。</remarks>
    public int TabSize
    {
        get => _tabSize;
        set => SetProperty(ref _tabSize, Math.Clamp(value, 1, 8));
    }

    /// <summary>按 Tab 是否插入空格而不是制表符。</summary>
    public bool UseSpaces
    {
        get => _useSpaces;
        set => SetProperty(ref _useSpaces, value);
    }

    /// <summary>编辑器字号；视图菜单的增大/减小/重置与设置文件共用这一份。</summary>
    public double FontSize
    {
        get => _fontSize;
        set => SetProperty(ref _fontSize, Math.Clamp(value, 8, 32));
    }

    /// <summary>底部状态栏是否显示（WPF 的「视图 → 状态栏」）。</summary>
    public bool ShowStatusBar
    {
        get => _showStatusBar;
        set => SetProperty(ref _showStatusBar, value);
    }

    /// <summary>光标所在行的淡色底。</summary>
    public bool HighlightCurrentLine
    {
        get => _highlightCurrentLine;
        set => SetProperty(ref _highlightCurrentLine, value);
    }

    /// <summary>把空格与制表符显示成可见符号。</summary>
    public bool ShowWhitespace
    {
        get => _showWhitespace;
        set => SetProperty(ref _showWhitespace, value);
    }

    /// <summary>在每级缩进处画竖线。</summary>
    public bool IndentGuides
    {
        get => _indentGuides;
        set => SetProperty(ref _indentGuides, value);
    }

    /// <summary>输入开括号时自动补闭括号。</summary>
    public bool AutoCloseBrackets
    {
        get => _autoCloseBrackets;
        set => SetProperty(ref _autoCloseBrackets, value);
    }

    /// <summary>新建查询的默认语言（编辑器下拉里的显示名，如 <c>C# Expression</c>）。</summary>
    public string DefaultLanguage
    {
        get => _defaultLanguage;
        set
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                SetProperty(ref _defaultLanguage, value);
            }
        }
    }
}
