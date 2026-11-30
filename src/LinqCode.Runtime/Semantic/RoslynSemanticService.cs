using System.Text;
using System.Xml;
using System.Xml.Linq;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Semantic.Completion;
using LinqCode.Runtime.Semantic.Definition;
using LinqCode.Runtime.Semantic.Signature;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace LinqCode.Runtime.Semantic;

/// <summary>基于 Roslyn 的语言服务：诊断、补全、悬停、重命名与格式化。</summary>
public sealed partial class RoslynSemanticService : ISemanticService
{
    private const string MappedPath = "query.linq";
    private const string LineDirective = "#line 1 \"query.linq\"";
    private readonly object _gate = new();
    private SemanticContext? _last;

    public Task<IReadOnlyList<DiagnosticInfo>> GetDiagnosticsAsync(
        DocumentSnapshot snapshot,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetDiagnostics(snapshot, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<CompletionItem>> GetCompletionsAsync(
        DocumentSnapshot snapshot,
        int caret,
        CancellationToken cancellationToken,
        CompletionMode mode = CompletionMode.Auto) =>
        Task.Run(() => GetCompletions(snapshot, caret, mode, cancellationToken), cancellationToken);

    public Task<QuickInfoResult?> GetQuickInfoAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetQuickInfo(snapshot, position, cancellationToken), cancellationToken);

    public Task<SignatureHelp> GetSignatureHelpAsync(
        DocumentSnapshot snapshot,
        int caret,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetSignatureHelp(snapshot, caret, cancellationToken), cancellationToken);

    public Task<DefinitionResult> GetDefinitionAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetDefinition(snapshot, position, cancellationToken), cancellationToken);

    public Task<DefinitionResult> DescribeDeclarationAsync(
        DocumentSnapshot snapshot,
        string declarationId,
        CancellationToken cancellationToken) =>
        Task.Run(() => DescribeDeclaration(snapshot, declarationId, cancellationToken), cancellationToken);

    public Task<RenameResult> RenameAsync(
        DocumentSnapshot snapshot,
        int position,
        string newName,
        CancellationToken cancellationToken) =>
        Task.Run(() => RenameAsyncCore(snapshot, position, newName, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<SourceRange>> FindReferencesAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => FindReferencesAsyncCore(snapshot, position, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<TypeMemberInfo>> GetMembersAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetMembers(snapshot, position, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<TextEdit>> FormatAsync(
        DocumentSnapshot snapshot,
        CancellationToken cancellationToken) =>
        Task.Run(() => FormatAsyncCore(snapshot, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<CodeFixInfo>> GetCodeFixesAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetCodeFixes(snapshot, position, cancellationToken), cancellationToken);
}
