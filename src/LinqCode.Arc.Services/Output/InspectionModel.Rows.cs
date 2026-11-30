using System.Globalization;
using LinqCode.Abstractions.Inspection;

namespace LinqCode.Arc.Services.Output;

// 三栏行集合的构建：每个方法先插一条标题行，再按 C#/IL/原生分别展开。
// 行集合一律整体替换（增量 Add 会与 ItemsControl 的容器生成撞车）。
public sealed partial class InspectionModel
{
    private void RebuildRows()
    {
        if (_methods.Count == 0)
        {
            _csharpLines = [];
            _ilLines = [];
            _nativeLines = [];
            NotifyRowsChanged();
            NativeEmptyHint = string.Empty;
            ResetSelection();
            return;
        }

        var csharp = new List<DeclarationLine>();
        var il = new List<DeclarationLine>();
        var native = new List<DeclarationLine>();
        Dictionary<int, NativeMethodDisassembly> nativeByToken = _native is null
            ? []
            : _native.Methods.ToDictionary(candidate => candidate.MetadataToken);

        for (var index = 0; index < _methods.Count; index++)
        {
            var method = _methods[index];
            csharp.Add(HeaderRow(method.DisplayName, index));
            il.Add(HeaderRow(method.DisplayName, index));
            native.Add(HeaderRow(method.DisplayName, index));

            foreach (var line in method.CSharp)
            {
                csharp.Add(new DeclarationLine(
                    line.IlOffset is { } offset ? string.Create(CultureInfo.InvariantCulture, $"IL_{offset:x4}") : string.Empty,
                    string.Empty,
                    line.Text,
                    line.IlOffset,
                    MethodIndex: index));
            }

            foreach (var line in method.Il)
            {
                var (operand, comment) = SplitComment(line.Operand);
                il.Add(new DeclarationLine(
                    string.Create(CultureInfo.InvariantCulture, $"IL_{line.Offset:x4}"),
                    line.OpCode,
                    operand,
                    line.Offset,
                    comment,
                    MethodIndex: index));
            }

            nativeByToken.TryGetValue(method.MetadataToken, out var nativeMethod);
            AddNativeRows(native, index, nativeMethod);
        }

        _csharpLines = csharp;
        _ilLines = il;
        _nativeLines = native;
        NotifyRowsChanged();
        NativeEmptyHint = DescribeNativeState();
        RestoreSelection();
    }

    private void AddNativeRows(List<DeclarationLine> rows, int methodIndex, NativeMethodDisassembly? native)
    {
        if (_native is null)
        {
            rows.Add(CommentRow(Loc("Results.Inspection.NativePending", "正在生成原生反汇编..."), methodIndex));
            return;
        }

        if (native is null)
        {
            rows.Add(CommentRow(
            Loc("Results.Inspection.NativeMissing", "没有返回此方法的原生指令（可能尚未 JIT，或宿主未提供）。"),
            methodIndex));
            return;
        }

        if (native.Instructions.Count == 0)
        {
            rows.Add(CommentRow("; " + (string.IsNullOrWhiteSpace(native.Error) ? "no native code" : native.Error), methodIndex));
            return;
        }

        // 绝对地址每台机器、每次 JIT 都不同；转成方法内的 L 偏移，三栏才能按行对照。
        var origin = ParseAddress(native.Instructions[0].Address);
        foreach (var instruction in native.Instructions)
        {
            var (mnemonic, operand) = SplitInstruction(instruction.Text);
            rows.Add(new DeclarationLine(
                RelativeAddress(instruction.Address, origin),
                mnemonic,
                operand,
                instruction.IlOffsetHint,
                MethodIndex: methodIndex));
        }
    }

    private static DeclarationLine HeaderRow(string text, int methodIndex) =>
        new(string.Empty, string.Empty, text, null, IsHeader: true, MethodIndex: methodIndex);

    private static DeclarationLine CommentRow(string text, int methodIndex) =>
        new(string.Empty, string.Empty, text, null, IsComment: true, MethodIndex: methodIndex);

    private string DescribeNativeState()
    {
        if (_native is null)
        {
            return string.Empty;
        }

        var error = _native.Methods
            .Select(method => method.Error)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        if (error is not null)
        {
            return error;
        }

        return _native.Methods.Count == 0 || _native.Methods.All(method => method.Instructions.Count == 0)
            ? Loc("Results.Inspection.NoNativeCode", "此产物没有可读取的本机代码。")
            : string.Empty;
    }

    private void NotifyRowsChanged()
    {
        RaisePropertyChanged(nameof(CSharpLines));
        RaisePropertyChanged(nameof(IlLines));
        RaisePropertyChanged(nameof(NativeLines));
        RaisePropertyChanged(nameof(CSharpCountText));
        RaisePropertyChanged(nameof(IlCountText));
        RaisePropertyChanged(nameof(NativeCountText));
        RaisePropertyChanged(nameof(IsCSharpEmpty));
        RaisePropertyChanged(nameof(IsIlEmpty));
        RaisePropertyChanged(nameof(IsNativeEmpty));
    }
}
