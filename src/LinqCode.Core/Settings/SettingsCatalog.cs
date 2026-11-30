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
public static partial class SettingsCatalog
{
    // 设置键：字符串常量是唯一的契约来源（配置文件、命令、UI 都引用它），不要改成字面量。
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

    /// <summary>目录里的全部条目（按页面顺序）。</summary>
    public static IEnumerable<SettingItem> AllItems => Pages.SelectMany(page => page.Items);

    /// <summary>按 key 找条目；找不到返回 null（配置文件里可能有已下线的条目）。</summary>
    public static SettingItem? Find(string key) =>
        AllItems.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal));
}
