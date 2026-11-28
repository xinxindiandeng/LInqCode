using ICSharpCode.AvalonEdit.Document;

namespace LinqCode.UI.Editor;

/// <summary>
/// 带行级检查点的注释/字符串判定：只在首次查询到某行时扫描一次，之后每次鼠标移动/按键
/// 都从该行起点续扫，不再复制整篇 <c>TextEditor.Text</c>、也不从第 0 个字符重扫。
/// </summary>
internal sealed class CodeContextIndex
{
    private readonly TextDocument _document;

    // _lineStates[k] 是第 k+1 行行首的扫描状态。文档改动后截断受影响的行，按需重建。
    private readonly List<CodeContextScanner.Checkpoint> _lineStates =
    [
        new(CodeContextScanner.ScanState.Code, 0, 0, []),
    ];

    public CodeContextIndex(TextDocument document)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _document.Changed += OnDocumentChanged;
    }

    public bool IsInCommentOrString(int offset)
    {
        if (offset <= 0 || _document.TextLength == 0)
        {
            return false;
        }

        // offset 是"字符之间的位置"：用 offset-1 定位行，否则位置正好落在换行符上时
        // 会被算进下一行，整行扫描却还没消费换行，两边结论会差一拍。
        var clamped = Math.Clamp(offset, 0, _document.TextLength);
        var line = _document.GetLineByOffset(clamped - 1);
        EnsureStates(line.LineNumber);

        var scanner = CodeContextScanner.Scanner.From(_lineStates[line.LineNumber - 1]);
        var length = clamped - line.Offset;
        if (length > 0)
        {
            // 多取一个字符当后视：//、/* 的分隔符可能正好跨在 offset 上，
            // 全篇扫描也只看得到"还没消费"的下一个字符。
            var copy = Math.Min(line.TotalLength, length + 1);
            scanner.Scan(_document.GetText(line.Offset, copy), 0, length);
        }

        return scanner.IsInCommentOrString;
    }

    private void EnsureStates(int lineNumber)
    {
        for (var known = _lineStates.Count; known < lineNumber; known++)
        {
            var line = _document.GetLineByNumber(known);
            var scanner = CodeContextScanner.Scanner.From(_lineStates[known - 1]);
            var length = line.TotalLength;
            scanner.Scan(_document.GetText(line.Offset, length), 0, length);
            _lineStates.Add(scanner.ToCheckpoint());
        }
    }

    private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        var lineNumber = _document.LineCount == 0
            ? 1
            : _document.GetLineByOffset(Math.Clamp(e.Offset, 0, _document.TextLength)).LineNumber;

        // 第 lineNumber 行行首的状态仍然有效，它之后的所有检查点都要重算。
        if (_lineStates.Count > lineNumber)
        {
            _lineStates.RemoveRange(lineNumber, _lineStates.Count - lineNumber);
        }
    }
}
