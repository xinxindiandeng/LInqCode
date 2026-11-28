using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Text;

namespace LinqCode.Arc.Editor;

public sealed partial class SemanticEditor
{
    // ------------------------------------------------------------------ 诊断与快速信息

    private void ScheduleDiagnostics()
    {
        var version = ++_diagnosticsVersion;
        _ = RefreshDiagnosticsAsync(version);
    }

    private async Task RefreshDiagnosticsAsync(int version)
    {
        try
        {
            await Task.Delay(DiagnosticsDelayMs).ConfigureAwait(true);
            if (version != _diagnosticsVersion)
            {
                return;
            }

            if (_document is not { SemanticService: { } service } document
                || document.IsSqlQuery
                || document.Code.Length == 0)
            {
                _diagnostics.Clear();
                return;
            }

            var diagnostics = await service
                .GetDiagnosticsAsync(document.CreateSnapshot(), CancellationToken.None)
                .ConfigureAwait(true);
            if (version != _diagnosticsVersion)
            {
                return;
            }

            _diagnostics.Set(diagnostics);
        }
        catch (Exception)
        {
            // 语言服务失败不能影响输入：保留上一批波浪线，下一次编辑会再试。
        }
    }

    private void ReportDiagnosticAt(int offset)
    {
        if (_document is not { } document)
        {
            return;
        }

        foreach (var diagnostic in _diagnostics.Diagnostics)
        {
            var start = OffsetOf(diagnostic.StartLine, diagnostic.StartColumn);
            var end = OffsetOf(diagnostic.EndLine, diagnostic.EndColumn);
            if (offset < start || offset > Math.Max(start + 1, end))
            {
                continue;
            }

            if (!string.Equals(_lastDiagnosticMessage, diagnostic.Message, StringComparison.Ordinal))
            {
                _lastDiagnosticMessage = diagnostic.Message;
                document.ReportStatus($"{diagnostic.Id}: {diagnostic.Message}");
            }

            return;
        }

        _lastDiagnosticMessage = null;
    }

    private int OffsetOf(int line, int column)
    {
        var document = _editor.Document;
        if (document.LineCount == 0)
        {
            return -1;
        }

        var target = document.GetLineByNumber(Math.Clamp(line, 1, document.LineCount));
        return target.Offset + Math.Clamp(column - 1, 0, target.Length);
    }
}
