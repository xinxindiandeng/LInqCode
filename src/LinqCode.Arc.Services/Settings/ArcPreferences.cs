namespace LinqCode.Arc.Services.Settings;

/// <summary>
/// Arc 前端的设置快照。字段语义与 WPF 版 <c>AppSettings</c> 对齐，
/// 但单独存一份：两个前端共用一个 settings.json 会出现「谁最后写谁赢」，模式也容易串。
/// </summary>
/// <remarks>
/// 这里刻意没有任何连接字符串、AI Key、口令字段：需要密钥的场景只允许存 <c>secret://</c> 引用，
/// 由平台密钥库解析；设置文件本身永远是可明文查看的普通配置。
/// </remarks>
public sealed record ArcPreferences
{
    /// <summary>界面语言；空字符串表示跟随系统。</summary>
    public string Culture { get; init; } = "zh-Hans";

    /// <summary>主题：<c>system</c> / <c>light</c> / <c>dark</c>。</summary>
    public string Theme { get; init; } = "system";

    /// <summary>编辑器字号（WPF 默认 13）。</summary>
    public double FontSize { get; init; } = 13;

    public bool WordWrap { get; init; }

    public bool HotReload { get; init; }

    /// <summary>结果转数据网格：Dump 的对象按成员名铺成一行横表。</summary>
    public bool ResultsToGrid { get; init; }

    /// <summary>自动生成表头：Dump 没写标题时用调用表达式的文本当标题。</summary>
    public bool AutoGenerateHeadings { get; init; }

    /// <summary>编辑器是否显示行号。</summary>
    public bool ShowLineNumbers { get; init; } = true;

    /// <summary>一级缩进的空格数，也是制表符的显示宽度。</summary>
    public int TabSize { get; init; } = 4;

    /// <summary>按 Tab 是否插入空格；关闭后插入真正的制表符。</summary>
    public bool UseSpaces { get; init; } = true;

    public bool ShowExplorer { get; init; } = true;

    public bool ShowResultsPanel { get; init; } = true;

    /// <summary>底部状态栏是否显示。</summary>
    public bool ShowStatusBar { get; init; } = true;

    /// <summary>
    /// 新建查询的默认语言：program / statements / expression / sql。
    /// 默认 statements 与 Arc 现有空白模板一致（模板只有注释，Expression 会直接编译报错）；
    /// WPF 版那边默认 expression 是它一直以来的行为，两边各自保留，互不打断。
    /// </summary>
    public string DefaultLanguage { get; init; } = "statements";

    /// <summary>光标所在行的淡色底。</summary>
    public bool HighlightCurrentLine { get; init; } = true;

    /// <summary>把空格与制表符显示成可见符号。</summary>
    public bool ShowWhitespace { get; init; }

    /// <summary>在每级缩进处画竖线。</summary>
    public bool IndentGuides { get; init; }

    /// <summary>输入开括号时自动补闭括号。</summary>
    public bool AutoCloseBrackets { get; init; } = true;

    /// <summary>最近文件列表保留条数；改动需要重启。</summary>
    public int RecentLimit { get; init; } = 20;

    /// <summary>启动时静默检查更新。</summary>
    public bool CheckOnStart { get; init; } = true;

    /// <summary>结果表格最多显示的行数；改动需要重启（组合根在启动时建格式化器）。</summary>
    public int MaxRows { get; init; } = 10000;

    /// <summary>结果对象的最大嵌套深度；改动需要重启。</summary>
    public int MaxDepth { get; init; } = 20;

    /// <summary>结果字符串的最大长度；改动需要重启。</summary>
    public int MaxStringLength { get; init; } = 1_000_000;

    /// <summary>是否进程隔离执行；改动需要重启（组合根在启动时决定）。</summary>
    public bool ProcessIsolation { get; init; }

    /// <summary>取消的软等待毫秒数；改动需要重启。</summary>
    public int SoftCancelMs { get; init; } = 2000;

    /// <summary>取消的硬超时毫秒数；改动需要重启。</summary>
    public int HardCancelMs { get; init; } = 5000;

    /// <summary>把损坏/手改出来的值收回到可用范围，避免一份坏配置让界面起不来。</summary>
    public ArcPreferences Normalize()
    {
        var soft = SoftCancelMs > 0 ? SoftCancelMs : 2000;
        var hard = HardCancelMs >= soft ? HardCancelMs : 5000;
        var theme = Theme?.Trim().ToLowerInvariant() switch
        {
            "light" => "light",
            "dark" => "dark",
            _ => "system",
        };
        var language = DefaultLanguage?.Trim().ToLowerInvariant() switch
        {
            "program" => "program",
            "expression" => "expression",
            "sql" => "sql",
            _ => "statements",
        };

        return this with
        {
            Culture = Culture?.Trim() ?? string.Empty,
            Theme = theme,
            DefaultLanguage = language,
            FontSize = Math.Clamp(FontSize, 8, 32),
            TabSize = Math.Clamp(TabSize, 1, 8),
            SoftCancelMs = soft,
            HardCancelMs = hard,
            MaxRows = Math.Clamp(MaxRows, 100, 1_000_000),
            MaxDepth = Math.Clamp(MaxDepth, 1, 100),
            MaxStringLength = Math.Clamp(MaxStringLength, 1_000, 10_000_000),
            RecentLimit = Math.Clamp(RecentLimit, 5, 100),
        };
    }
}
