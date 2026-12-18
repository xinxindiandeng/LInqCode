using System.Collections;
using System.Data;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Grid;

public partial class GridView : UserControl
{
    // 复制与导出：有选中取选中，没选中取整页；导出走 CSV 写盘。
    /// <summary>复制当前选中行；无选中行时复制当前页。</summary>
    public void CopySelection()
    {
        if (DataSource is null)
        {
            return;
        }

        try
        {
            Clipboard.SetText(DataSource.CopyRows(GetSelectedOrPageItems()));
            StatusText.Text = Loc("Grid.Copied");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private List<object?> GetSelectedOrPageItems()
    {
        var items = DataGrid.SelectedItems
            .Cast<object>()
            .Select(item => DataGrid.Items.IndexOf(item))
            .Where(index => index >= 0 && index < _pageItems.Count)
            .OrderBy(index => index)
            .Select(index => _pageItems[index])
            .ToList();

        if (items.Count == 0)
        {
            items.AddRange(_pageItems);
        }

        return items;
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) => CopySelection();

    internal static string BuildCsvFilter()
    {
        var csv = Loc("Grid.FileTypeCsv");
        var all = Loc("Grid.FileTypeAll");
        return $"{csv} (*.csv)|*.csv|{all} (*.*)|*.*";
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (DataSource is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc("Grid.ExportCsv"),
            FileName = "results.csv",
            DefaultExt = ".csv",
            Filter = BuildCsvFilter(),
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            File.WriteAllText(
                dialog.FileName,
                DataSource.ToCsv(GetSelectedOrPageItems()),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            StatusText.Text = Loc("Grid.Exported");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }
}
