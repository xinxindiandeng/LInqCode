using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Core.Settings;
using LinqCode.Localization;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;
using WpfGrid = System.Windows.Controls.Grid;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// 设置弹窗：左侧分类、右侧条目、上方搜索。条目本身由共享目录
/// <see cref="SettingsCatalog"/> 决定，本类只负责「怎么画」。
/// </summary>
/// <remarks>
/// <para>
/// 原先这里是四个写死的输入框（语言 / 隔离 / 两个超时）。改成目录驱动之后，
/// 增删设置项只需要动内核目录与绑定器，界面不用改一行——两个前端也因此能保持同一套选项。
/// </para>
/// <para>
/// 行内容用代码生成而不是 DataTemplate：设置项只有勾选 / 下拉 / 数字三种形态，
/// 代码里能一次性把「标签 + 描述 + 需重启徽标 + 错误行」排对；用模板反而要写三个模板选择器。
/// </para>
/// </remarks>
public partial class SettingsDialog : Window
{
    /// <summary>左侧分类项；ToString 直接给列表显示用，两个前端保持同一种做法。</summary>
    private sealed record PageEntry(string Id, string Title)
    {
        public override string ToString() => Title;
    }

    private readonly UiPreferencesSettingsBinder _binder;
    private readonly SettingsEditor _editor;
    private readonly ILocalizer? _localizer;
    private readonly Dictionary<string, TextBox> _numberBoxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBlock> _rowErrors = new(StringComparer.Ordinal);
    private bool _reloading;

    public SettingsDialog(UiPreferences current, string? initialSearch = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);

        _localizer = LocalizationHub.Current;
        _binder = new UiPreferencesSettingsBinder(current);
        _editor = new SettingsEditor(_binder, Resolve);

        PreviewKeyDown += OnPreviewKeyDown;
        ReloadPages();

        // 命令面板「功能搜索」选中某项后直达设置：预填搜索词把列表过滤到该条目。
        if (!string.IsNullOrEmpty(initialSearch))
        {
            SearchBox.Text = initialSearch;
        }

        Loaded += (_, _) => SearchBox.Focus();
    }

    /// <summary>当前草稿（已应用的改动都在里面）。</summary>
    public UiPreferences Preferences => _binder.Current;

    /// <summary>点了「应用」或「确定」且通过校验后触发；宿主据此即时生效并落盘。</summary>
    public event EventHandler<UiPreferences>? Applied;

    private string Resolve(string key) => _localizer?[key] ?? key;

    private Brush MutedBrush() => TryFindResource("MutedForegroundBrush") as Brush ?? Brushes.Gray;

    private Brush ErrorBrush() => TryFindResource("ErrorBrush") as Brush ?? Brushes.IndianRed;
}
