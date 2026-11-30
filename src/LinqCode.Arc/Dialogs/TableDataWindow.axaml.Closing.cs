using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Database;
using LinqCode.Arc.Localization;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

public partial class TableDataWindow : Window
{
    // 关闭：有未保存改动时先确认，确认流程与窗口关闭事件必须同片，否则会静默丢改动。
    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !IsDirty)
        {
            return;
        }

        e.Cancel = true;
        if (!await ConfirmDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        _closeConfirmed = true;
        Close();
    }

    private Task<bool> ConfirmDiscardAsync()
    {
        if (!IsDirty)
        {
            return Task.FromResult(true);
        }

        return new ConfirmDialog(
                L["App.Title"],
                L["Dialog.TableData.DiscardPrompt"],
                L["Dialog.TableData.Close"])
            .ShowDialog<bool>(this);
    }
}