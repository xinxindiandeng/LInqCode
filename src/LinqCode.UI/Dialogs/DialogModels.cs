namespace LinqCode.UI.Dialogs;

/// <summary>连接对话框展示的驱动信息；由组合根从驱动注册表映射，UI 不直接依赖驱动程序集。</summary>
public sealed record ConnectionDriverOption(string Id, string Name);

/// <summary>连接测试结果；错误文本必须已脱敏，不得包含明文密码。</summary>
public sealed record ConnectionTestResult(bool Success, string? Error);

/// <summary>
/// 设置弹窗可编辑的那部分配置；由组合根映射到 settings.json 的对应字段。
/// </summary>
/// <remarks>
/// 字段与 <see cref="LinqCode.Core.Settings.SettingsCatalog"/> 的条目一一对应：
/// 目录里增加一条设置，这里加一个 init 属性，绑定器加一行映射即可。
/// 这里只放「界面能改」的项，密钥、连接串等一律不进来。
/// </remarks>
public sealed record UiPreferences
{
    public string Culture { get; init; } = "zh-Hans";

    public bool ProcessIsolation { get; init; } = true;

    public int SoftCancelMs { get; init; } = 2000;

    public int HardCancelMs { get; init; } = 5000;

    public string Theme { get; init; } = "system";

    public bool ShowResultsPanel { get; init; } = true;

    public bool ShowExplorer { get; init; } = true;

    /// <summary>底部状态栏是否显示。</summary>
    public bool ShowStatusBar { get; init; } = true;

    public double FontSize { get; init; } = 13;

    public bool WordWrap { get; init; }

    public bool ShowLineNumbers { get; init; } = true;

    /// <summary>一级缩进宽度（空格数）；同时决定制表符的显示宽度。</summary>
    public int TabSize { get; init; } = 4;

    /// <summary>按 Tab 是否插入空格；关闭后插入真正的制表符。</summary>
    public bool UseSpaces { get; init; } = true;

    public bool HotReload { get; init; }

    /// <summary>新建查询的默认语言：program / statements / expression / sql。</summary>
    public string DefaultLanguage { get; init; } = "expression";

    /// <summary>光标所在行的淡色底。</summary>
    public bool HighlightCurrentLine { get; init; } = true;

    /// <summary>把空格与制表符显示成可见符号。</summary>
    public bool ShowWhitespace { get; init; }

    /// <summary>在每级缩进处画竖线。</summary>
    public bool IndentGuides { get; init; }

    /// <summary>输入开括号时自动补闭括号。</summary>
    public bool AutoCloseBrackets { get; init; } = true;

    /// <summary>结果转数据网格：Dump 的对象按成员名铺成一行横表。</summary>
    public bool ResultsToGrid { get; init; }

    /// <summary>自动生成表头：Dump 没写标题时用调用表达式的文本当标题。</summary>
    public bool AutoGenerateHeadings { get; init; }

    public int MaxRows { get; init; } = 10000;

    public int MaxDepth { get; init; } = 20;

    public int MaxStringLength { get; init; } = 1_000_000;

    /// <summary>最近文件列表保留条数。</summary>
    public int RecentLimit { get; init; } = 20;

    /// <summary>未保存查询的恢复快照间隔（秒）。</summary>
    public int AutoSaveSeconds { get; init; } = 30;

    /// <summary>启动时静默检查更新。</summary>
    public bool CheckOnStart { get; init; } = true;

    public static UiPreferences Default { get; } = new();
}
