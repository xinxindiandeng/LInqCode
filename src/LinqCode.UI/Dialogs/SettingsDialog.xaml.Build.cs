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

public partial class SettingsDialog : Window
{
    // 构建界面：页签、条目、行、控件。控件类型映射表在 BuildControl，加类型只改这一处。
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
}
