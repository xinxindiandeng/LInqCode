using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

public partial class InspectionPanel : UserControl
{
    // 三栏联动：C# ↔ IL ↔ 原生 的行定位换算。三栏任意两栏的映射都在这一片。
    private void RestoreSelection()
    {
        _syncing = true;
        try
        {
            if (_selectedMethod >= 0 && _selectedMethod < _csharpRows.Count(row => row.IsHeader))
            {
                SelectHeader(_selectedMethod);
            }

            if (_selectedIlOffset is { } offset)
            {
                SelectOffset(IlList, _ilRows, _selectedMethod, offset);
                SelectOffset(CSharpList, _csharpRows, _selectedMethod, offset);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncFrom(List<InspectionRow> sourceRows, ListBox source)
    {
        if (_syncing || source.SelectedItem is not InspectionRow row)
        {
            return;
        }

        _selectedMethod = row.MethodIndex;
        _selectedIlOffset = row.IlOffset;

        _syncing = true;
        try
        {
            if (!ReferenceEquals(source, CSharpList))
            {
                SelectHeaderIn(CSharpList, _csharpRows, row.MethodIndex);
            }

            if (!ReferenceEquals(source, IlList))
            {
                SelectHeaderIn(IlList, _ilRows, row.MethodIndex);
            }

            if (!ReferenceEquals(source, NativeList))
            {
                SelectHeaderIn(NativeList, _nativeRows, row.MethodIndex);
            }

            if (row.IsHeader || row.IsComment)
            {
                return;
            }

            if (ReferenceEquals(source, NativeList))
            {
                SyncFromNative(row);
                return;
            }

            if (row.IlOffset is { } offset)
            {
                if (ReferenceEquals(source, CSharpList))
                {
                    SelectOffset(IlList, _ilRows, row.MethodIndex, offset);
                }
                else
                {
                    SelectOffset(CSharpList, _csharpRows, row.MethodIndex, offset);
                }

                SelectNativeApprox(row.MethodIndex, offset);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncFromNative(InspectionRow row)
    {
        var nativeLines = LinesOf(_nativeRows, row.MethodIndex);
        var ordinal = nativeLines.FindIndex(line => line.Text == row.Text && line.Address == row.Address);
        if (ordinal < 0)
        {
            ordinal = 0;
        }

        var ilLines = LinesOf(_ilRows, row.MethodIndex);
        if (ilLines.Count == 0)
        {
            return;
        }

        var ilOrdinal = MapOrdinal(ordinal, nativeLines.Count, ilLines.Count);
        var target = ilLines[ilOrdinal];
        SelectRow(IlList, _ilRows, target);
        if (target.IlOffset is { } offset)
        {
            _selectedIlOffset = offset;
            SelectOffset(CSharpList, _csharpRows, row.MethodIndex, offset);
        }
    }

    private void SelectNativeApprox(int methodIndex, int ilOffset)
    {
        var ilLines = LinesOf(_ilRows, methodIndex);
        var nativeLines = LinesOf(_nativeRows, methodIndex);
        if (ilLines.Count == 0 || nativeLines.Count == 0)
        {
            return;
        }

        var ilOrdinal = ilLines.FindIndex(line => line.IlOffset == ilOffset);
        if (ilOrdinal < 0)
        {
            ilOrdinal = 0;
        }

        SelectRow(NativeList, _nativeRows, nativeLines[MapOrdinal(ilOrdinal, ilLines.Count, nativeLines.Count)]);
    }

    private static int MapOrdinal(int ordinal, int fromCount, int toCount)
    {
        if (fromCount <= 1 || toCount <= 1)
        {
            return 0;
        }

        var scaled = (int)Math.Round(ordinal * (toCount - 1.0) / (fromCount - 1));
        return Math.Clamp(scaled, 0, toCount - 1);
    }

    private static List<InspectionRow> LinesOf(List<InspectionRow> rows, int methodIndex) =>
        rows.Where(row => !row.IsHeader && !row.IsComment && row.MethodIndex == methodIndex).ToList();
}
