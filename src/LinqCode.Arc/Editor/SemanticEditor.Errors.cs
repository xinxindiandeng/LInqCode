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
    /// <summary>转到下一个错误（F8）：从光标往后找，到底后绕回第一个；没有错误时什么都不做。</summary>
    public Task GoToNextErrorAsync() => GoToErrorAsync(forward: true);

    /// <summary>转到上一个错误（Shift+F8）：从光标往前找，到顶后绕回最后一个。</summary>
    public Task GoToPreviousErrorAsync() => GoToErrorAsync(forward: false);

    private async Task GoToErrorAsync(bool forward)
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        IReadOnlyList<DiagnosticInfo> diagnostics;
        try
        {
            diagnostics = await service
                .GetDiagnosticsAsync(document.CreateSnapshot(), CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 语义服务失败不打断编辑：诊断只是导航依据。
            return;
        }

        var errors = diagnostics
            .Where(diagnostic => diagnostic.IsError)
            .Select(diagnostic => (
                Start: OffsetOf(diagnostic.StartLine, diagnostic.StartColumn),
                End: OffsetOf(diagnostic.EndLine, diagnostic.EndColumn)))
            .Where(item => item.Start >= 0)
            .OrderBy(item => item.Start)
            .ToList();
        if (errors.Count == 0)
        {
            return;
        }

        var caret = _editor.CaretOffset;
        var index = forward
            ? errors.FindIndex(item => item.Start > caret)
            : errors.FindLastIndex(item => item.Start < caret);
        var target = index >= 0 ? errors[index] : (forward ? errors[0] : errors[^1]);

        var length = Math.Max(1, target.End - target.Start);
        GoToSpan(new SourceRange(target.Start, length));
    }
}
