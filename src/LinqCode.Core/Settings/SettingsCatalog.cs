namespace LinqCode.Core.Settings;

/// <summary>
/// 设置项的取值形态。只区分「怎么编辑」，不区分「存到哪个字段」——
/// 存储映射由各前端的 <see cref="ISettingsBinder"/> 负责。
/// </summary>
public enum SettingKind
{
    /// <summary>勾选框。</summary>
    Toggle,

    /// <summary>下拉单选，取值见 <see cref="SettingItem.Options"/>。</summary>
    Choice,

    /// <summary>数字输入，范围见 <see cref="SettingItem.Min"/> / <see cref="SettingItem.Max"/>。</summary>
    Number,
}

/// <summary>下拉选项；<see cref="LabelKey"/> 是资源键，界面按当前语言解析。</summary>
public sealed record SettingOption(string Value, string LabelKey);

/// <summary>
/// 一条设置项的元数据。这里只有「怎么显示、怎么校验」，没有值——
/// 值存在各前端自己的设置快照里，弹窗通过 <see cref="ISettingsBinder"/> 读写。
/// </summary>
/// <param name="Key">稳定标识，同时是绑定键，改动会让旧配置文件里的该项回到默认值。</param>
/// <param name="LabelKey">标题资源键。</param>
/// <param name="Kind">编辑形态。</param>
/// <param name="RequiresRestart">改动后要重启才生效；弹窗据此显示徽标，而不是骗用户「已生效」。</param>
/// <param name="DescriptionKey">副标题资源键；无副标题时为 null。</param>
/// <param name="UnitKey">数字项的单位资源键（毫秒 / 行 / 字符）；无单位时为 null。</param>
/// <param name="Min">数字下限（含）。</param>
/// <param name="Max">数字上限（含）。</param>
/// <param name="Keywords">搜索别名，空格分隔；用来让「字号」能被 font/zoom 搜到。</param>
/// <param name="Options">下拉选项；<see cref="Kind"/> 为 <see cref="SettingKind.Choice"/> 时必须有值。</param>
/// <param name="Default">出厂默认值，供「重置」使用；与各前端设置模型的默认值必须一致。</param>
public sealed record SettingItem(
    string Key,
    string LabelKey,
    SettingKind Kind,
    bool RequiresRestart = false,
    string? DescriptionKey = null,
    string? UnitKey = null,
    double Min = 0,
    double Max = 0,
    string? Keywords = null,
    IReadOnlyList<SettingOption>? Options = null,
    object? Default = null)
{
    /// <summary>下拉项实际取值；非下拉项为空。</summary>
    public IReadOnlyList<SettingOption> ChoiceOptions => Options ?? [];

    /// <summary>副标题是否有内容；界面据此决定要不要占一行。</summary>
    public bool HasDescription => !string.IsNullOrEmpty(DescriptionKey);

    /// <summary>单位是否有内容。</summary>
    public bool HasUnit => !string.IsNullOrEmpty(UnitKey);

    /// <summary>
    /// 把草稿值收成该类型：类型不认识或缺失时退回出厂默认值（不是「区间下限」），
    /// 否则一份缺字段的旧配置会让字号显示成 8 而不是 13。
    /// </summary>
    public object Coerce(object? value) => Kind switch
    {
        SettingKind.Toggle => value is bool flag ? flag : Fallback(),
        SettingKind.Number => value is IConvertible convertible && value is not string
            ? Math.Clamp(convertible.ToDouble(null), Min, Max)
            : Fallback(),
        _ => Options?.FirstOrDefault(option =>
                string.Equals(option.Value, value as string, StringComparison.Ordinal))?.Value
            ?? Fallback(),
    };

    /// <summary>该条的出厂默认值，已按类型与区间收敛。</summary>
    private object Fallback() => Kind switch
    {
        SettingKind.Toggle => Default is bool flag && flag,
        SettingKind.Number => Default is IConvertible number && Default is not string
            ? Math.Clamp(number.ToDouble(null), Min, Max)
            : Min,
        _ => Default as string ?? Options?[0].Value ?? string.Empty,
    };
}

/// <summary>一组设置项；<see cref="TitleKey"/> 为 null 表示不显示分组标题。</summary>
public sealed record SettingGroup(string Id, string? TitleKey, IReadOnlyList<SettingItem> Items);

/// <summary>一个设置页（左侧分类里的一项）。</summary>
public sealed record SettingPage(string Id, string TitleKey, IReadOnlyList<SettingGroup> Groups)
{
    /// <summary>该页全部条目，按显示顺序。</summary>
    public IEnumerable<SettingItem> Items => Groups.SelectMany(group => group.Items);
}

/// <summary>
/// 设置弹窗的共享目录：页 / 组 / 条目只有一份，两个前端（WPF 与 Avalonia）都照它渲染。
/// </summary>
/// <remarks>
/// <para>
/// 为什么目录放内核而不是各写一份：两边条目文案、范围、是否需要重启必须一致，
/// 否则同一台机器上换前端会看到两套设置。界面只决定「长什么样」，不决定「有哪些」。
/// </para>
/// <para>
/// 条目只在对应前端声明支持时才显示（<see cref="ISettingsBinder.IsSupported"/>）：
/// 宁可少一条，也不要摆一个改了不起作用的开关。
/// </para>
/// </remarks>
public static class SettingsCatalog
{
    /// <summary>界面语言；空字符串表示跟随系统。</summary>
    public const string Culture = "ui.culture";

    public const string Theme = "ui.theme";

    public const string FontSize = "ui.fontSize";

    public const string ShowExplorer = "view.showExplorer";

    public const string WordWrap = "editor.wordWrap";

    public const string ShowLineNumbers = "editor.showLineNumbers";

    public const string TabSize = "editor.tabSize";

    public const string UseSpaces = "editor.useSpaces";

    public const string HotReload = "editor.hotReload";

    public const string ShowResultsPanel = "results.showPanel";

    public const string MaxRows = "results.maxRows";

    public const string MaxDepth = "results.maxDepth";

    public const string MaxStringLength = "results.maxStringLength";

    public const string ProcessIsolation = "execution.processIsolation";

    public const string SoftCancelMs = "execution.softCancelMs";

    public const string HardCancelMs = "execution.hardCancelMs";

    public const string DefaultLanguage = "execution.defaultLanguage";

    public const string CheckOnStart = "updates.checkOnStart";

    public const string AutoSaveSeconds = "files.autoSaveSeconds";

    public const string RecentLimit = "files.recentLimit";

    public const string ShowStatusBar = "view.showStatusBar";

    public const string ToGrid = "results.toGrid";

    public const string AutoGenerateHeadings = "results.autoGenerateHeadings";

    public const string HighlightCurrentLine = "editor.highlightCurrentLine";

    public const string ShowWhitespace = "editor.showWhitespace";

    public const string IndentGuides = "editor.indentGuides";

    public const string AutoCloseBrackets = "editor.autoCloseBrackets";

    /// <summary>语言下拉的三项，与设置文件里的取值一一对应。</summary>
    private static readonly IReadOnlyList<SettingOption> CultureOptions =
    [
        new(string.Empty, "Settings.General.Culture.System"),
        new("zh-Hans", "Settings.General.Culture.ZhHans"),
        new("en", "Settings.General.Culture.En"),
    ];

    private static readonly IReadOnlyList<SettingOption> ThemeOptions =
    [
        new("system", "Settings.Appearance.Theme.System"),
        new("light", "Settings.Appearance.Theme.Light"),
        new("dark", "Settings.Appearance.Theme.Dark"),
    ];

    /// <summary>新建查询的默认语言；取值与 <see cref="LinqCode.Core.Queries.QueryKind"/> 的持久化名一致。</summary>
    private static readonly IReadOnlyList<SettingOption> DefaultLanguageOptions =
    [
        new("program", "Settings.General.DefaultLanguage.Program"),
        new("statements", "Settings.General.DefaultLanguage.Statements"),
        new("expression", "Settings.General.DefaultLanguage.Expression"),
        new("sql", "Settings.General.DefaultLanguage.Sql"),
    ];

    /// <summary>全部页面，顺序即左侧分类顺序。</summary>
    public static IReadOnlyList<SettingPage> Pages { get; } =
    [
        new("general", "Settings.Page.General",
        [
            new("general", null,
            [
                new(Culture, "Settings.General.Culture", SettingKind.Choice,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.General.Culture.Description",
                    Keywords: "language culture 语言 区域 locale",
                    Options: CultureOptions, Default: string.Empty),
                new(ProcessIsolation, "Settings.General.ProcessIsolation", SettingKind.Toggle,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.General.ProcessIsolation.Description",
                    Keywords: "process isolation inproc 进程 隔离 沙箱", Default: true),
                new(SoftCancelMs, "Settings.General.SoftCancelMs", SettingKind.Number,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.General.SoftCancelMs.Description",
                    UnitKey: "Settings.Unit.Milliseconds",
                    Min: 100,
                    Max: 600_000,
                    Keywords: "cancel timeout soft 取消 超时", Default: 2000d),
                new(HardCancelMs, "Settings.General.HardCancelMs", SettingKind.Number,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.General.HardCancelMs.Description",
                    UnitKey: "Settings.Unit.Milliseconds",
                    Min: 100,
                    Max: 600_000,
                    Keywords: "cancel timeout hard kill 取消 超时 强制", Default: 5000d),
                new(DefaultLanguage, "Settings.General.DefaultLanguage", SettingKind.Choice,
                    DescriptionKey: "Settings.General.DefaultLanguage.Description",
                    Keywords: "language kind new query 默认 语言 新建 program statements expression sql",
                    Options: DefaultLanguageOptions, Default: "expression"),
                new(CheckOnStart, "Settings.General.CheckOnStart", SettingKind.Toggle,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.General.CheckOnStart.Description",
                    Keywords: "update startup check 更新 启动 检查", Default: true),
                new(AutoSaveSeconds, "Settings.General.AutoSaveSeconds", SettingKind.Number,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.General.AutoSaveSeconds.Description",
                    UnitKey: "Settings.Unit.Seconds",
                    Min: 5,
                    Max: 3600,
                    Keywords: "autosave recovery snapshot 自动保存 恢复 间隔", Default: 30d),
                new(RecentLimit, "Settings.General.RecentLimit", SettingKind.Number,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.General.RecentLimit.Description",
                    UnitKey: "Settings.Unit.Files",
                    Min: 5,
                    Max: 100,
                    Keywords: "recent files history 最近 文件 数量", Default: 20d),
            ]),
        ]),

        new("appearance", "Settings.Page.Appearance",
        [
            new("appearance", null,
            [
                new(Theme, "Settings.Appearance.Theme", SettingKind.Choice,
                    Keywords: "theme dark light 主题 深色 浅色 外观",
                    Options: ThemeOptions, Default: "system"),
                new(FontSize, "Settings.Appearance.FontSize", SettingKind.Number,
                    DescriptionKey: "Settings.Appearance.FontSize.Description",
                    UnitKey: "Settings.Unit.Points",
                    Min: 8,
                    Max: 32,
                    Keywords: "font size zoom 字号 字体 缩放", Default: 13d),
                new(ShowExplorer, "Settings.Appearance.ShowExplorer", SettingKind.Toggle,
                    DescriptionKey: "Settings.Appearance.ShowExplorer.Description",
                    Keywords: "explorer sidebar 资源管理器 侧栏", Default: true),
                new(ShowStatusBar, "Settings.Appearance.ShowStatusBar", SettingKind.Toggle,
                    DescriptionKey: "Settings.Appearance.ShowStatusBar.Description",
                    Keywords: "status bar 状态栏", Default: true),
            ]),
        ]),

        new("editor", "Settings.Page.Editor",
        [
            new("editor", null,
            [
                new(WordWrap, "Settings.Editor.WordWrap", SettingKind.Toggle,
                    DescriptionKey: "Settings.Editor.WordWrap.Description",
                    Keywords: "wrap word 换行 自动换行", Default: false),
                new(ShowLineNumbers, "Settings.Editor.ShowLineNumbers", SettingKind.Toggle,
                    DescriptionKey: "Settings.Editor.ShowLineNumbers.Description",
                    Keywords: "line numbers gutter 行号", Default: true),
                new(TabSize, "Settings.Editor.TabSize", SettingKind.Number,
                    DescriptionKey: "Settings.Editor.TabSize.Description",
                    UnitKey: "Settings.Unit.Spaces",
                    Min: 1,
                    Max: 8,
                    Keywords: "tab indent width 制表符 缩进 宽度 空格",
                    Default: 4d),
                new(UseSpaces, "Settings.Editor.UseSpaces", SettingKind.Toggle,
                    DescriptionKey: "Settings.Editor.UseSpaces.Description",
                    Keywords: "tab spaces indent 制表符 空格 缩进", Default: true),
                new(HotReload, "Settings.Editor.HotReload", SettingKind.Toggle,
                    DescriptionKey: "Settings.Editor.HotReload.Description",
                    Keywords: "hot reload 热重载 自动重跑", Default: false),
                new(HighlightCurrentLine, "Settings.Editor.HighlightCurrentLine", SettingKind.Toggle,
                    DescriptionKey: "Settings.Editor.HighlightCurrentLine.Description",
                    Keywords: "current line highlight 当前行 高亮", Default: true),
                new(ShowWhitespace, "Settings.Editor.ShowWhitespace", SettingKind.Toggle,
                    DescriptionKey: "Settings.Editor.ShowWhitespace.Description",
                    Keywords: "whitespace spaces tabs 空白字符 空格 制表符 显示", Default: false),
                new(IndentGuides, "Settings.Editor.IndentGuides", SettingKind.Toggle,
                    DescriptionKey: "Settings.Editor.IndentGuides.Description",
                    Keywords: "indent guides 缩进 参考线 对齐", Default: false),
                new(AutoCloseBrackets, "Settings.Editor.AutoCloseBrackets", SettingKind.Toggle,
                    DescriptionKey: "Settings.Editor.AutoCloseBrackets.Description",
                    Keywords: "bracket auto close 括号 自动闭合", Default: true),
            ]),
        ]),

        new("results", "Settings.Page.Results",
        [
            new("results", null,
            [
                new(ShowResultsPanel, "Settings.Results.ShowPanel", SettingKind.Toggle,
                    DescriptionKey: "Settings.Results.ShowPanel.Description",
                    Keywords: "results panel 结果 面板 输出", Default: true),
                new(ToGrid, "Settings.Results.ToGrid", SettingKind.Toggle,
                    DescriptionKey: "Settings.Results.ToGrid.Description",
                    Keywords: "grid table rows 数据网格 横表 结果", Default: false),
                new(AutoGenerateHeadings, "Settings.Results.AutoGenerateHeadings", SettingKind.Toggle,
                    DescriptionKey: "Settings.Results.AutoGenerateHeadings.Description",
                    Keywords: "heading title caption 表头 标题 自动", Default: false),
                new(MaxRows, "Settings.Results.MaxRows", SettingKind.Number,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.Results.MaxRows.Description",
                    UnitKey: "Settings.Unit.Rows",
                    Min: 100,
                    Max: 1_000_000,
                    Keywords: "rows limit table 行数 上限 分页", Default: 10000d),
                new(MaxDepth, "Settings.Results.MaxDepth", SettingKind.Number,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.Results.MaxDepth.Description",
                    UnitKey: "Settings.Unit.Levels",
                    Min: 1,
                    Max: 100,
                    Keywords: "depth nested 深度 嵌套", Default: 20d),
                new(MaxStringLength, "Settings.Results.MaxStringLength", SettingKind.Number,
                    RequiresRestart: true,
                    DescriptionKey: "Settings.Results.MaxStringLength.Description",
                    UnitKey: "Settings.Unit.Characters",
                    Min: 1_000,
                    Max: 10_000_000,
                    Keywords: "string length truncate 字符串 长度 截断", Default: 1000000d),
            ]),
        ]),
    ];

    /// <summary>目录里的全部条目（按页面顺序）。</summary>
    public static IEnumerable<SettingItem> AllItems => Pages.SelectMany(page => page.Items);

    /// <summary>按 key 找条目；找不到返回 null（配置文件里可能有已下线的条目）。</summary>
    public static SettingItem? Find(string key) =>
        AllItems.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal));

    /// <summary>
    /// 过滤出当前前端该显示的页面：先按绑定器支持面裁剪，再按搜索词裁剪。
    /// </summary>
    /// <param name="search">搜索词；空串表示不过滤。</param>
    /// <param name="resolve">资源键解析器；由界面传入当前语言的解析函数。</param>
    /// <param name="isSupported">该前端是否支持某条；null 表示全部支持。</param>
    /// <remarks>
    /// 命中页标题时保留整页，这样搜「外观」不会只剩「主题」一条，用户还能顺带看到同页的其他选项。
    /// </remarks>
    public static IReadOnlyList<SettingPage> Filter(
        Func<string, string> resolve,
        string? search = null,
        Func<string, bool>? isSupported = null)
    {
        ArgumentNullException.ThrowIfNull(resolve);

        var tokens = Tokenize(search);
        var pages = new List<SettingPage>(Pages.Count);

        foreach (var page in Pages)
        {
            var pageHit = MatchesText(resolve(page.TitleKey), tokens);
            var groups = new List<SettingGroup>(page.Groups.Count);

            foreach (var group in page.Groups)
            {
                var items = group.Items
                    .Where(item => isSupported?.Invoke(item.Key) != false)
                    .Where(item => tokens.Length == 0 || pageHit || MatchesItem(item, resolve, tokens))
                    .ToList();

                if (items.Count > 0)
                {
                    groups.Add(group with { Items = items });
                }
            }

            if (groups.Count > 0)
            {
                pages.Add(page with { Groups = groups });
            }
        }

        return pages;
    }

    /// <summary>把搜索词切成 token；空词或纯空白返回空数组。</summary>
    public static string[] Tokenize(string? search) =>
        string.IsNullOrWhiteSpace(search)
            ? []
            : search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool MatchesItem(SettingItem item, Func<string, string> resolve, string[] tokens)
    {
        var haystack = string.Join(
            ' ',
            resolve(item.LabelKey),
            item.HasDescription ? resolve(item.DescriptionKey!) : string.Empty,
            item.Keywords ?? string.Empty,
            item.Key);

        return MatchesText(haystack, tokens);
    }

    private static bool MatchesText(string haystack, string[] tokens)
    {
        if (tokens.Length == 0)
        {
            return true;
        }

        // 多个词按「全部命中」处理：搜「字体 大」时不该冒出只含「字体」的条目。
        foreach (var token in tokens)
        {
            if (haystack.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
        }

        return true;
    }
}
