using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LinqCode.Arc.Services.Results;
using ControlsNs = LinqCode.Abstractions.Results;

namespace LinqCode.Arc.Shell;

/// <summary>
/// 控件块的事件接线：原生控件 → <see cref="ControlsNs.ControlEvent"/> → 脚本。
/// </summary>
/// <remarks>
/// 【判定留在这里，处理留在脚本】与 WPF 版一致：这边只说「谁、发生了什么、当前值」，
/// 要不要触发 handler、控件状态怎么更新全在脚本侧。
/// <para>
/// 【为什么每个 Handler 都先比一次旧值】控件模板初始化会触发 TextChanged / ValueChanged /
/// SelectionChanged，那时脚本还没跑（或已结束），发出去会被当成「无人认领」把整块标灰。
/// 比一次模型里的旧值就能把「模板回填」与「用户真的改了」分开。
/// </para>
/// </remarks>
public partial class OutputPane
{
    /// <summary>正在把脚本给的初值写进多选列表：这期间的 SelectionChanged 不算用户操作。</summary>
    private bool _syncingMultiSelection;

    private static Task SendAsync(ControlNode node, ControlsNs.ControlEvent controlEvent) =>
        node.Owner is { } owner ? owner.SendAsync(controlEvent) : Task.CompletedTask;

    private async void OnControlButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ButtonNode node })
        {
            await SendAsync(node, new ControlsNs.ControlEvent(node.ControlId, ControlsNs.ControlEventKind.Click));
        }
    }

    private async void OnControlLinkClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: HyperlinkNode node })
        {
            return;
        }

        if (string.IsNullOrEmpty(node.Href))
        {
            // 带回调的链接：点一下回传 Click，由脚本自己打开页面或做别的事。
            await SendAsync(node, new ControlsNs.ControlEvent(node.ControlId, ControlsNs.ControlEventKind.Click));
            return;
        }

        if (Uri.TryCreate(node.Href, UriKind.Absolute, out var uri)
            && TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
        {
            await launcher.LaunchUriAsync(uri);
        }
    }

    private async void OnControlTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox box || box.DataContext is not TextBoxNode node)
        {
            return;
        }

        var text = box.Text ?? string.Empty;
        if (string.Equals(text, node.Text, StringComparison.Ordinal))
        {
            return;
        }

        node.Text = text;
        await SendAsync(node, new ControlsNs.ControlEvent(node.ControlId, ControlsNs.ControlEventKind.TextInput, Text: text));
    }

    private async void OnControlTextKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || box.DataContext is not TextBoxNode node || e.Key != Key.Enter)
        {
            return;
        }

        // 多行框里回车是换行，Ctrl+回车才提交；单行框回车即提交（Util.ReadLine 靠这一条收线）。
        if (node.IsMultiline && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        e.Handled = true;
        var text = box.Text ?? string.Empty;
        node.Text = text;
        await SendAsync(node, new ControlsNs.ControlEvent(node.ControlId, ControlsNs.ControlEventKind.Submit, Text: text));
    }

    private async void OnControlToggleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: CheckNode or RadioNode } toggle)
        {
            return;
        }

        var node = (ControlNode)toggle.DataContext!;
        await SendAsync(
            node,
            new ControlsNs.ControlEvent(node.ControlId, ControlsNs.ControlEventKind.Checked, Checked: toggle.IsChecked == true));
    }

    private async void OnControlSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.DataContext is not SelectNode node)
        {
            return;
        }

        var index = combo.SelectedIndex;
        if (index < 0 || index == node.SelectedIndex)
        {
            return;
        }

        node.SelectedIndex = index;
        await SendAsync(
            node,
            new ControlsNs.ControlEvent(node.ControlId, ControlsNs.ControlEventKind.Selection, SelectedIndexes: [index]));
    }

    private void OnControlMultiSelectLoaded(object? sender, RoutedEventArgs e)
    {
        // 多选列表的初值只能在这里补：ListBox 没有可写的 SelectedIndexes 绑定。
        if (sender is not ListBox { Selection: { } selection } list || list.DataContext is not MultiSelectNode node)
        {
            return;
        }

        // 逐个 Select 会各发一次 SelectionChanged（[0] 之后才是 [0,2]），那几条都是回填噪声，
        // 不是用户操作，用闸门整段挡掉。
        _syncingMultiSelection = true;
        try
        {
            foreach (var index in node.SelectedIndexes)
            {
                if (index >= 0 && index < node.Options.Count)
                {
                    selection.Select(index);
                }
            }
        }
        finally
        {
            _syncingMultiSelection = false;
        }
    }

    private async void OnControlGotFocus(object? sender, FocusChangedEventArgs e) =>
        await SendFocusAsync(e.Source, ControlsNs.ControlEventKind.Focus);

    private async void OnControlLostFocus(object? sender, RoutedEventArgs e) =>
        await SendFocusAsync(e.Source, ControlsNs.ControlEventKind.Blur);

    private static Task SendFocusAsync(object? source, ControlsNs.ControlEventKind kind)
    {
        // 冒泡上来的是控件内部的可视元素（文本框里的 presenter），DataContext 仍是那个节点。
        if (source is Control { DataContext: ControlNode node } && node.ControlId.Length > 0)
        {
            return SendAsync(node, new ControlsNs.ControlEvent(node.ControlId, kind));
        }

        return Task.CompletedTask;
    }

    private async void OnControlMultiSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingMultiSelection || sender is not ListBox list || list.DataContext is not MultiSelectNode node)
        {
            return;
        }

        var indexes = list.Selection?.SelectedIndexes?.Order().ToArray() ?? [];
        if (indexes.SequenceEqual(node.SelectedIndexes))
        {
            return;
        }

        node.SelectedIndexes = indexes;
        await SendAsync(
            node,
            new ControlsNs.ControlEvent(node.ControlId, ControlsNs.ControlEventKind.Selection, SelectedIndexes: indexes));
    }

    private async void OnControlRangeChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (sender is not Slider slider || slider.DataContext is not RangeNode node)
        {
            return;
        }

        var value = (int)Math.Round(slider.Value);
        if (value == node.Value)
        {
            return;
        }

        node.Value = value;
        await SendAsync(
            node,
            new ControlsNs.ControlEvent(node.ControlId, ControlsNs.ControlEventKind.Range, Numeric: value));
    }

    private async void OnControlFileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: FileNode node })
        {
            return;
        }

        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            // 没有存储提供者就没法选文件：标灰比让用户对着按钮空点好。
            if (node.Owner is { } owner)
            {
                owner.IsDead = true;
            }

            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false });
        if (files.Count == 0)
        {
            return;
        }

        var name = files[0].Name;
        node.FileName = name;
        await SendAsync(node, new ControlsNs.ControlEvent(node.ControlId, ControlsNs.ControlEventKind.File, Text: name));
    }
}
