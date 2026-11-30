using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

public partial class InspectionPanel : UserControl
{
    // 行模型：一个列表项（表头/指令/文档行）的展示字段。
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
