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

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (_reloading)
        {
            return;
        }

        _editor.SearchText = SearchBox.Text ?? string.Empty;
        ReloadPages();
    }

    private void OnPageChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_reloading || PageList.SelectedItem is not PageEntry entry)
        {
            return;
        }

        _editor.SelectedPageId = entry.Id;
        BuildItems();
    }

    private void OnResetClick(object? sender, RoutedEventArgs e)
    {
        _editor.ResetAll();
        BuildItems();
        SetStatus(string.Empty, error: false);
    }

    private void OnApplyClick(object? sender, RoutedEventArgs e) => Commit();

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (Commit())
        {
            Close(true);
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        _editor.Discard();
        Close(false);
    }

    /// <summary>把界面上的值收进草稿、校验、写回绑定器；失败时留在弹窗并标红对应的行。</summary>
    private bool Commit()
    {
        // 数字框只在提交时读文本：边打字边解析会把「1.」这种中间态判成错误。
        foreach (var pair in _numberBoxes)
        {
            var error = _editor.SetNumber(pair.Key, pair.Value.Text);
            ShowRowError(pair.Key, error);
            if (error is not null)
            {
                SetStatus(_editor.ErrorText(error), error: true);
                return false;
            }
        }

        if (!_editor.TryApply(out var changed, out var errorKey))
        {
            SetStatus(errorKey is null ? string.Empty : _editor.ErrorText(errorKey), error: true);
            return false;
        }

        if (changed.Count > 0)
        {
            Applied?.Invoke(this, Preferences);
        }

        SetStatus(
            _editor.RestartRequired
                ? _editor.Resolve("Settings.Dialog.RestartNote")
                : changed.Count > 0 ? _editor.Resolve("Settings.Dialog.Applied") : string.Empty,
            error: _editor.RestartRequired);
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
                Foreground = Brush("MutedForegroundBrush", Brushes.Gray),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var item in items)
        {
            ItemPanel.Children.Add(BuildRow(item));
        }
    }

    private Control BuildRow(SettingItem item)
    {
        var grid = new Grid
        {
            Margin = new Thickness(0, 0, 0, 18),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock
        {
            Text = _editor.Label(item),
            FontWeight = FontWeight.SemiBold,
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
                BorderBrush = Brush("BorderBrush", Brushes.Gray),
                Child = new TextBlock
                {
                    Text = _editor.Resolve("Settings.Dialog.RestartBadge"),
                    FontSize = 10,
                    Foreground = Brush("MutedForegroundBrush", Brushes.Gray),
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
                Foreground = Brush("MutedForegroundBrush", Brushes.Gray),
            });
        }

        var error = new TextBlock
        {
            Foreground = Brush("ErrorBrush", Brushes.IndianRed),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0),
            IsVisible = false,
        };
        text.Children.Add(error);
        _rowErrors[item.Key] = error;

        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        var control = BuildControl(item);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);

        return grid;
    }

    private Control BuildControl(SettingItem item)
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
                box.IsCheckedChanged += (_, _) =>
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
                var panel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var input = new TextBox
                {
                    Text = _editor.Text(item.Key),
                    Width = 94,
                    VerticalContentAlignment = VerticalAlignment.Center,
                };
                _numberBoxes[item.Key] = input;
                panel.Children.Add(input);

                if (item.HasUnit)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = _editor.Unit(item),
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = Brush("MutedForegroundBrush", Brushes.Gray),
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
            block.IsVisible = false;
            block.Text = string.Empty;
            return;
        }

        block.Text = _editor.ErrorText(errorKey);
        block.IsVisible = true;
    }

    private void SetStatus(string text, bool error)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? Brush("ErrorBrush", Brushes.IndianRed)
            : Brush("MutedForegroundBrush", Brushes.Gray);
    }

    private string Resolve(string key) => ArcLocalizationHub.Current?[key] ?? key;

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;
}
