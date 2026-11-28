using LinqCode.Abstractions.Execution;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Compilation;

internal static class DiagnosticMapper
{
    public static DiagnosticInfo Map(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetMappedLineSpan();
        var start = span.StartLinePosition;
        var end = span.EndLinePosition;
        var filePath = span.HasMappedPath && span.Path == "query.linq" ? null : span.Path;

        return new DiagnosticInfo(
            diagnostic.Id,
            MapSeverity(diagnostic.Severity),
            diagnostic.GetMessage(),
            start.Line + 1,
            start.Character + 1,
            end.Line + 1,
            end.Character + 1,
            string.IsNullOrEmpty(filePath) ? null : filePath);
    }

    private static Abstractions.Execution.DiagnosticSeverity MapSeverity(Microsoft.CodeAnalysis.DiagnosticSeverity severity) =>
        severity switch
        {
            Microsoft.CodeAnalysis.DiagnosticSeverity.Error => Abstractions.Execution.DiagnosticSeverity.Error,
            Microsoft.CodeAnalysis.DiagnosticSeverity.Warning => Abstractions.Execution.DiagnosticSeverity.Warning,
            Microsoft.CodeAnalysis.DiagnosticSeverity.Info => Abstractions.Execution.DiagnosticSeverity.Info,
            _ => Abstractions.Execution.DiagnosticSeverity.Hidden,
        };
}
