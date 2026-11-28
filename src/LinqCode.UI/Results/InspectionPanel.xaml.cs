using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

public partial class InspectionPanel : UserControl
{
    public static readonly DependencyProperty InspectionProperty = DependencyProperty.Register(
        nameof(Inspection),
        typeof(QueryInspection),
        typeof(InspectionPanel),
        new PropertyMetadata(null, OnInspectionChanged));

    public static readonly DependencyProperty NativeInspectionProperty = DependencyProperty.Register(
        nameof(NativeInspection),
        typeof(NativeInspectionResult),
        typeof(InspectionPanel),
        new PropertyMetadata(null, OnInspectionChanged));

    private readonly List<InspectionRow> _csharpRows = [];
    private readonly List<InspectionRow> _ilRows = [];
    private readonly List<InspectionRow> _nativeRows = [];
    private bool _syncing;
    private int _selectedMethod = -1;
    private int? _selectedIlOffset;

    public InspectionPanel()
    {
        InitializeComponent();
    }

    public QueryInspection? Inspection
    {
        get => (QueryInspection?)GetValue(InspectionProperty);
        set => SetValue(InspectionProperty, value);
    }

    public NativeInspectionResult? NativeInspection
    {
        get => (NativeInspectionResult?)GetValue(NativeInspectionProperty);
        set => SetValue(NativeInspectionProperty, value);
    }

    private static void OnInspectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((InspectionPanel)d).Rebuild();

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

    private static string? FormatIlOffset(int? offset) =>
        offset is { } value
            ? string.Create(CultureInfo.InvariantCulture, $"IL_{value:X4}")
            : null;

    /// <summary>把常量操作数尾部的 <c>// 十进制</c> 注释拆出，便于用弱化颜色显示。</summary>
    private static (string Operands, string? Comment) SplitComment(string operand)
    {
        var index = operand.IndexOf("  // ", StringComparison.Ordinal);
        return index < 0
            ? (operand, null)
            : (operand[..index], operand[index..]);
    }

    /// <summary>X64 指令文本为 <c>助记符\t操作数</c>，拆成两列显示。</summary>
    private static (string Mnemonic, string Operands) SplitInstruction(string text)
    {
        var index = text.IndexOf('\t');
        return index < 0
            ? (text, string.Empty)
            : (text[..index], text[(index + 1)..]);
    }

    private static string ExpandTabs(string text)
    {
        if (!text.Contains('\t', StringComparison.Ordinal))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length + 16);
        foreach (var character in text)
        {
            if (character == '\t')
            {
                builder.Append(' ', 8 - builder.Length % 8);
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static ulong? ParseAddress(string address) =>
        ulong.TryParse(address, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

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

    private void OnCSharpSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SyncFrom(_csharpRows, CSharpList);

    private void OnIlSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SyncFrom(_ilRows, IlList);

    private void OnNativeSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SyncFrom(_nativeRows, NativeList);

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

    public void SetPanes(bool showCSharp, bool showNative)
    {
        CSharpColumn.Width = showCSharp ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        CSharpPane.Visibility = showCSharp ? Visibility.Visible : Visibility.Collapsed;
        CSharpSplitter.Visibility = showCSharp ? Visibility.Visible : Visibility.Collapsed;

        NativeColumn.Width = showNative ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        NativePane.Visibility = showNative ? Visibility.Visible : Visibility.Collapsed;
        NativeSplitter.Visibility = showNative ? Visibility.Visible : Visibility.Collapsed;
    }

    private sealed class InspectionRow
    {
        public string Text { get; init; } = string.Empty;

        public string? Address { get; init; }

        public string? Mnemonic { get; init; }

        public string? Operands { get; init; }

        public string? Comment { get; init; }

        public bool IsHeader { get; init; }

        public bool IsComment { get; init; }

        public int MethodIndex { get; init; }

        public int? IlOffset { get; init; }
    }
}
