using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

public partial class InspectionPanel : UserControl
{
    // 建行：把 C# 声明树与原生反汇编摊平成三个列表的行。
    private void Rebuild()
    {
        var methods = Inspection?.AllMethods.ToArray() ?? [];
        var nativeByToken = NativeInspection?.Methods.ToDictionary(method => method.MetadataToken) ?? [];

        _csharpRows.Clear();
        _ilRows.Clear();
        _nativeRows.Clear();

        for (var index = 0; index < methods.Length; index++)
        {
            var method = methods[index];
            AddHeader(_csharpRows, method.DisplayName, index);
            AddHeader(_ilRows, method.DisplayName, index);

            nativeByToken.TryGetValue(method.MetadataToken, out var native);
            AddHeader(_nativeRows, method.DisplayName, index);

            foreach (var line in method.CSharp)
            {
                _csharpRows.Add(new InspectionRow
                {
                    Text = line.Text,
                    Address = FormatIlOffset(line.IlOffset),
                    MethodIndex = index,
                    IlOffset = line.IlOffset,
                });
            }

            foreach (var line in method.Il)
            {
                var (operands, comment) = SplitComment(line.Operand);
                _ilRows.Add(new InspectionRow
                {
                    Text = ExpandTabs(line.Text),
                    Address = FormatIlOffset(line.Offset),
                    Mnemonic = line.OpCode,
                    Operands = operands,
                    Comment = comment,
                    MethodIndex = index,
                    IlOffset = line.Offset,
                });
            }

            AddNativeRows(index, native);
        }

        if (methods.Length > 0)
        {
            var footer = LocalizationHub.Current?["Results.Inspection.ILSpyFooter"]
                ?? "Press Shift+Alt+R to open in ILSpy";
            var last = methods.Length - 1;
            _csharpRows.Add(new InspectionRow { Text = footer, IsComment = true, MethodIndex = last });
            _ilRows.Add(new InspectionRow { Text = footer, IsComment = true, MethodIndex = last });
        }

        CSharpList.ItemsSource = null;
        IlList.ItemsSource = null;
        NativeList.ItemsSource = null;
        CSharpList.ItemsSource = _csharpRows;
        IlList.ItemsSource = _ilRows;
        NativeList.ItemsSource = _nativeRows;

        var empty = methods.Length == 0;
        EmptyOverlay.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        EmptyOverlay.Text = Inspection is { Notes.Count: > 0 } inspectionWithNotes
            ? inspectionWithNotes.Notes[0]
            : LocalizationHub.Current?["Results.Inspection.Empty"]
                ?? "Run a query to inspect IL.";
        PaneGrid.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;

        if (!empty)
        {
            RestoreSelection();
        }
    }

    private static void AddHeader(List<InspectionRow> rows, string text, int methodIndex) =>
        rows.Add(new InspectionRow { Text = text, IsHeader = true, MethodIndex = methodIndex });

    private void AddNativeRows(int methodIndex, NativeMethodDisassembly? native)
    {
        if (native is null)
        {
            _nativeRows.Add(new InspectionRow
            {
                Text = LocalizationHub.Current?["Results.Inspection.NativePending"] ?? "Generating native disassembly...",
                IsComment = true,
                MethodIndex = methodIndex,
            });
            return;
        }

        if (native.Instructions.Count == 0)
        {
            _nativeRows.Add(new InspectionRow
            {
                Text = "; " + (native.Error ?? "no native code"),
                IsComment = true,
                MethodIndex = methodIndex,
            });
            return;
        }

        var start = ParseAddress(native.Instructions[0].Address);
        foreach (var instruction in native.Instructions)
        {
            var address = start is { } origin && ParseAddress(instruction.Address) is { } current
                ? "L" + (current - origin).ToString("x4", CultureInfo.InvariantCulture)
                : instruction.Address;
            var (mnemonic, operands) = SplitInstruction(instruction.Text);
            _nativeRows.Add(new InspectionRow
            {
                Text = ExpandTabs(instruction.Text),
                Address = address,
                Mnemonic = mnemonic,
                Operands = operands,
                MethodIndex = methodIndex,
            });
        }
    }
}
