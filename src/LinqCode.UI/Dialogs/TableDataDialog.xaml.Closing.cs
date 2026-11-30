using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Database;
using LinqCode.Localization;

namespace LinqCode.UI.Dialogs;

public partial class TableDataDialog : Window
{
    // 关闭：有未保存改动时确认。OnClosing 是唯一入口，TryClose 负责走「确认后放行」。
    private void OnCloseClick(object sender, RoutedEventArgs e) => TryClose();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose && IsDirty() && !ConfirmDiscard())
        {
            e.Cancel = true;
            return;
        }

        base.OnClosing(e);
    }

    private void TryClose()
    {
        if (IsDirty() && !ConfirmDiscard())
        {
            return;
        }

        _allowClose = true;
        Close();
    }
}