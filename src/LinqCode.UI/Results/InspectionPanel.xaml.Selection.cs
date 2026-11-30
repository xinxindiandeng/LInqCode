using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

public partial class InspectionPanel : UserControl
{
    // 选中：三个列表的选中事件与按行/按偏移/按表头的定位。_syncing 防重入在此闭环。
    private void OnCSharpSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SyncFrom(_csharpRows, CSharpList);

    private void OnIlSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SyncFrom(_ilRows, IlList);

    private void OnNativeSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SyncFrom(_nativeRows, NativeList);

    private void SelectHeader(int methodIndex)
    {
        SelectHeaderIn(CSharpList, _csharpRows, methodIndex);
        SelectHeaderIn(IlList, _ilRows, methodIndex);
        SelectHeaderIn(NativeList, _nativeRows, methodIndex);
    }

    private static void SelectHeaderIn(ListBox list, List<InspectionRow> rows, int methodIndex)
    {
        var index = rows.FindIndex(row => row.IsHeader && row.MethodIndex == methodIndex);
        if (index >= 0)
        {
            list.SelectedIndex = index;
            list.ScrollIntoView(rows[index]);
        }
    }

    private static void SelectOffset(ListBox list, List<InspectionRow> rows, int methodIndex, int offset)
    {
        var index = rows.FindIndex(row => !row.IsHeader && row.MethodIndex == methodIndex && row.IlOffset == offset);
        if (index < 0)
        {
            index = rows.FindIndex(row => !row.IsHeader && row.MethodIndex == methodIndex);
        }

        if (index >= 0)
        {
            list.SelectedIndex = index;
            list.ScrollIntoView(rows[index]);
        }
    }

    private static void SelectRow(ListBox list, List<InspectionRow> rows, InspectionRow row)
    {
        var index = rows.IndexOf(row);
        if (index >= 0)
        {
            list.SelectedIndex = index;
            list.ScrollIntoView(row);
        }
    }
}
