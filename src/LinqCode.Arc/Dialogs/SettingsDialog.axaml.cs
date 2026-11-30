using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Settings;
using LinqCode.Core.Settings;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 设置弹窗（Avalonia）：左侧分类、右侧条目、上方搜索，条目来自共享目录
/// <see cref="SettingsCatalog"/>，与 WPF 版逐项对齐。
/// </summary>
/// <remarks>
/// 与 WPF 版一样用代码生成行，而不是 DataTemplate：设置项只有勾选 / 下拉 / 数字三种形态，
/// 代码里能一次排好「标题 + 需重启徽标 + 描述 + 错误行」；Avalonia 的
/// <c>ToggleButton</c> 又没有 <c>Checked</c>/<c>Unchecked</c> 事件（AVLN2000），用 <c>IsCheckedChanged</c> 统一处理。
/// </remarks>
public partial class SettingsDialog : Window
{
    /// <summary>左侧分类项。<see cref="ToString"/> 直接给列表显示用——Avalonia 这一版没有 DisplayMemberPath。</summary>
    private sealed record PageEntry(string Id, string Title)
    {
        public override string ToString() => Title;
    }

    private readonly ArcSettingsBinder _binder;
    private readonly SettingsEditor _editor;
    private readonly Dictionary<string, TextBox> _numberBoxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBlock> _rowErrors = new(StringComparer.Ordinal);
    private bool _reloading;

    public SettingsDialog()
        : this(new ArcPreferences())
    {
    }

    public SettingsDialog(ArcPreferences current, string? initialSearch = null)
    {
        InitializeComponent();

        _binder = new ArcSettingsBinder(current);
        _editor = new SettingsEditor(_binder, Resolve);

        KeyDown += OnKeyDown;
        ReloadPages();
        if (!string.IsNullOrWhiteSpace(initialSearch))
        {
            // 功能搜索选中设置项时直接落到对应条目上，用户不必再手打一遍。
            SearchBox.Text = initialSearch;
        }

        Opened += (_, _) => SearchBox.Focus();
    }

    /// <summary>当前草稿（已应用的改动都在里面）。</summary>
    public ArcPreferences Preferences => _binder.Current;

    /// <summary>点了「应用」或「确定」且通过校验后触发；宿主据此即时生效并落盘。</summary>
    public event EventHandler<ArcPreferences>? Applied;

    /// <summary>当前可见页数（离屏验收用来断言「目录有、绑定器也支持」）。</summary>
    public int PageCount => _editor.VisiblePages.Count;

    /// <summary>当前页条目数。</summary>
    public int ItemCount => _editor.Items.Count;

    /// <summary>当前页命中的设置项键（离屏验收用）。</summary>
    /// <remarks>
    /// 断言「这两条在」而不是「一共几条」：目录每加一条命中同一关键词的设置，
    /// 按条数的断言就会变红，而真正要守住的是「绑定器没漏挂 tabSize / useSpaces」。
    /// </remarks>
    public IReadOnlyList<string> VisibleKeys => _editor.Items.Select(item => item.Key).ToArray();

    /// <summary>给离屏验收用：等价于在搜索框里打字。</summary>
    public void SetSearch(string text) => SearchBox.Text = text;

    private string Resolve(string key) => ArcLocalizationHub.Current?[key] ?? key;

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;
}
