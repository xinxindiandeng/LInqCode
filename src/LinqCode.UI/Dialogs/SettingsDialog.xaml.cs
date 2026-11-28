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

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_reloading)
        {
            return;
        }

        _editor.SearchText = SearchBox.Text;
        ReloadPages();
    }

    private void OnPageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_reloading || PageList.SelectedItem is not PageEntry entry)
        {
            return;
        }

        _editor.SelectedPageId = entry.Id;
        BuildItems();
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        _editor.ResetAll();
        BuildItems();
        StatusText.Foreground = MutedBrush();
        StatusText.Text = string.Empty;
    }

    private void OnApplyClick(object sender, RoutedEventArgs e) => Commit();

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (Commit())
        {
            DialogResult = true;
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        _editor.Discard();
        DialogResult = false;
    }

    /// <summary>把界面上的值收进草稿、校验、写回绑定器。校验失败时停在弹窗里并标红对应的行。</summary>
    private bool Commit()
    {
        // 数字框的文本只在「提交」时读取：边打字边解析会把「1.」这种中间态当错误，
        // 也会让「8.9」在失焦前后给出两个不同的值。
        foreach (var pair in _numberBoxes)
        {
            var error = _editor.SetNumber(pair.Key, pair.Value.Text);
            ShowRowError(pair.Key, error);
            if (error is not null)
            {
                StatusText.Foreground = ErrorBrush();
                StatusText.Text = _editor.ErrorText(error);
                return false;
            }
        }

        if (!_editor.TryApply(out var changed, out var errorKey))
        {
            StatusText.Foreground = ErrorBrush();
            StatusText.Text = errorKey is null ? string.Empty : _editor.ErrorText(errorKey);
            return false;
        }

        if (changed.Count > 0)
        {
            Applied?.Invoke(this, Preferences);
        }

        StatusText.Foreground = _editor.RestartRequired ? ErrorBrush() : MutedBrush();
        StatusText.Text = _editor.RestartRequired
            ? _editor.Resolve("Settings.Dialog.RestartNote")
            : changed.Count > 0 ? _editor.Resolve("Settings.Dialog.Applied") : string.Empty;

        // 应用后按钮仍然可用：继续改继续点，不必关掉弹窗。
        return true;
    }

    private void ReloadPages()
    {
        _reloading = true;
        try
        {
            var entries = _editor.VisiblePages
                .Select(page => new PageEntry(page.Id, _editor.Resolve(page.TitleKey)))
                .ToList();

            PageList.ItemsSource = entries;
            var index = entries.FindIndex(entry =>
                string.Equals(entry.Id, _editor.SelectedPageId, StringComparison.Ordinal));
            PageList.SelectedIndex = index >= 0 ? index : entries.Count > 0 ? 0 : -1;

            if (PageList.SelectedIndex >= 0)
            {
                _editor.SelectedPageId = entries[PageList.SelectedIndex].Id;
            }
        }
        finally
        {
            _reloading = false;
        }

        BuildItems();
    }

    private void BuildItems()
    {
        ItemPanel.Children.Clear();
        _numberBoxes.Clear();
        _rowErrors.Clear();

        var items = _editor.Items;
        if (items.Count == 0)
        {
            ItemPanel.Children.Add(new TextBlock
            {
                Text = _editor.Resolve("Settings.Dialog.NoMatch"),
                Foreground = MutedBrush(),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var item in items)
        {
            ItemPanel.Children.Add(BuildRow(item));
        }
    }

    private FrameworkElement BuildRow(SettingItem item)
    {
        var grid = new WpfGrid { Margin = new Thickness(0, 0, 0, 18) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock
        {
            Text = _editor.Label(item),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });

        if (item.RequiresRestart)
        {
            header.Children.Add(new Border
            {
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(6, 2, 6, 2),
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)FindResource("BorderBrush"),
                Child = new TextBlock
                {
                    Text = _editor.Resolve("Settings.Dialog.RestartBadge"),
                    FontSize = 10,
                    Foreground = MutedBrush(),
                },
            });
        }

        text.Children.Add(header);

        if (item.HasDescription)
        {
            text.Children.Add(new TextBlock
            {
                Text = _editor.Description(item),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 16, 0),
                Foreground = MutedBrush(),
            });
        }

        var error = new TextBlock
        {
            Foreground = ErrorBrush(),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        text.Children.Add(error);
        _rowErrors[item.Key] = error;

        WpfGrid.SetColumn(text, 0);
        grid.Children.Add(text);

        var control = BuildControl(item);
        control.VerticalAlignment = VerticalAlignment.Center;
        WpfGrid.SetColumn(control, 1);
        grid.Children.Add(control);

        return grid;
    }

    private FrameworkElement BuildControl(SettingItem item)
    {
        switch (item.Kind)
        {
            case SettingKind.Toggle:
            {
                var box = new CheckBox
                {
                    IsChecked = _editor.Value(item.Key) is true,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                box.Click += (_, _) =>
                {
                    var error = _editor.SetToggle(item.Key, box.IsChecked == true);
                    ShowRowError(item.Key, error);
                };
                return box;
            }

            case SettingKind.Choice:
            {
                var combo = new ComboBox { MinWidth = 170 };
                var current = _editor.Value(item.Key) as string ?? string.Empty;
                var index = 0;
                for (var i = 0; i < item.ChoiceOptions.Count; i++)
                {
                    var option = item.ChoiceOptions[i];
                    combo.Items.Add(new ComboBoxItem { Content = _editor.OptionLabel(option), Tag = option.Value });
                    if (string.Equals(option.Value, current, StringComparison.Ordinal))
                    {
                        index = i;
                    }
                }

                combo.SelectedIndex = item.ChoiceOptions.Count > 0 ? index : -1;
                combo.SelectionChanged += (_, _) =>
                {
                    var value = (combo.SelectedItem as ComboBoxItem)?.Tag as string;
                    var error = _editor.SetChoice(item.Key, value);
                    ShowRowError(item.Key, error);
                };
                return combo;
            }

            default:
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                var input = new TextBox
                {
                    Text = _editor.Text(item.Key),
                    Width = 94,
                    Padding = new Thickness(6, 3, 6, 3),
                    Background = (Brush)FindResource("PanelAltBrush"),
                    Foreground = (Brush)FindResource("ForegroundBrush"),
                    BorderBrush = (Brush)FindResource("BorderBrush"),
                    VerticalContentAlignment = VerticalAlignment.Center,
                };
                _numberBoxes[item.Key] = input;
                panel.Children.Add(input);

                if (item.HasUnit)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = _editor.Unit(item),
                        Margin = new Thickness(8, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = MutedBrush(),
                    });
                }

                return panel;
            }
        }
    }

    private void ShowRowError(string key, string? errorKey)
    {
        if (!_rowErrors.TryGetValue(key, out var block))
        {
            return;
        }

        if (errorKey is null)
        {
            block.Visibility = Visibility.Collapsed;
            block.Text = string.Empty;
            return;
        }

        block.Text = _editor.ErrorText(errorKey);
        block.Visibility = Visibility.Visible;
    }

    private string Resolve(string key) => _localizer?[key] ?? key;

    private Brush MutedBrush() => TryFindResource("MutedForegroundBrush") as Brush ?? Brushes.Gray;

    private Brush ErrorBrush() => TryFindResource("ErrorBrush") as Brush ?? Brushes.IndianRed;
}
