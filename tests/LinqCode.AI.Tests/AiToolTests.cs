using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.AI.Approval;
using LinqCode.AI.InlineEdit;
using LinqCode.AI.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.AI.Tests;

public sealed class AiToolTests
{
    [Fact]
    public void CatalogExposesExpectedTools()
    {
        var catalog = CreateCatalog(new FakeWorkspace("var x = 1;"));

        Assert.Equal(
            [
                "get_compile_errors",
                "get_last_run_summary",
                "get_schema",
                "list_memory",
                "list_scripts",
                "load_skill",
                "read_memory",
                "read_other_script",
                "read_sample",
                "read_script",
                "read_selection",
                "replace_selection",
                "run_script",
                "search_samples",
                "write_memory",
                "write_script",
            ],
            catalog.Tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ReadScriptReturnsVersionHashAndCode()
    {
        var workspace = new FakeWorkspace("var x = 1;");
        var catalog = CreateCatalog(workspace);

        var result = await InvokeAsync(catalog, "read_script");

        Assert.Contains("v1", result, StringComparison.Ordinal);
        Assert.Contains("var x = 1;", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompileErrorsUseSemanticService()
    {
        var catalog = CreateCatalog(
            new FakeWorkspace("var x = ;"),
            semantic: new FakeSemanticService());

        var result = await InvokeAsync(catalog, "get_compile_errors");

        Assert.Contains("CS1002", result, StringComparison.Ordinal);
        Assert.Contains("2:5", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SchemaToolUsesAccessorPort()
    {
        var schema = new FakeSchemaAccessor();
        var catalog = CreateCatalog(new FakeWorkspace("x"), schema: schema);

        var result = await InvokeAsync(
            catalog,
            "get_schema",
            new Dictionary<string, object?> { ["table"] = "Users" });

        Assert.Equal("table:Users", result);
        Assert.Equal("Users", schema.LastTable);
    }

    [Fact]
    public async Task WriteToolCreatesProposalWithoutApplying()
    {
        var workspace = new FakeWorkspace("var x = 1;");
        var edits = CreateEdits(workspace);
        var prompt = new FakePrompt(AiApprovalDecision.Allowed);
        var catalog = CreateCatalog(workspace, edits: edits, prompt: prompt);

        var result = await InvokeAsync(
            catalog,
            "write_script",
            new Dictionary<string, object?> { ["newText"] = "var x = 2;" });

        Assert.Contains("proposal", result, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("var x = 1;", workspace.Current!.Document.Code);
        Assert.NotNull(edits.Pending);
        Assert.True(prompt.Requests.Single().IsWrite);
        Assert.Contains("-var x = 1;", prompt.Requests.Single().Diff, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeniedWriteReturnsReasonAndDoesNotCreateProposal()
    {
        var workspace = new FakeWorkspace("var x = 1;");
        var edits = CreateEdits(workspace);
        var prompt = new FakePrompt(AiApprovalDecision.Denied);
        var catalog = CreateCatalog(workspace, edits: edits, prompt: prompt);

        var result = await InvokeAsync(
            catalog,
            "write_script",
            new Dictionary<string, object?> { ["newText"] = "var x = 2;" });

        Assert.Contains("denied", result, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("var x = 1;", workspace.Current!.Document.Code);
        Assert.Null(edits.Pending);
    }

    [Fact]
    public async Task DeniedRunDoesNotInvokeRunner()
    {
        var runner = new FakeRunner();
        var catalog = CreateCatalog(
            new FakeWorkspace("x"),
            prompt: new FakePrompt(AiApprovalDecision.Denied),
            runner: runner);

        var result = await InvokeAsync(catalog, "run_script");

        Assert.Contains("denied", result, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task ApprovedRunReturnsExistingChannelOutput()
    {
        var runner = new FakeRunner();
        var catalog = CreateCatalog(
            new FakeWorkspace("x"),
            prompt: new FakePrompt(AiApprovalDecision.Allowed),
            runner: runner);

        var result = await InvokeAsync(catalog, "run_script");

        Assert.Equal("1 row", result);
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task SessionApprovalIsReusedForSameTool()
    {
        var prompt = new FakePrompt(AiApprovalDecision.AllowedForSession);
        var catalog = CreateCatalog(
            new FakeWorkspace("var x = 1;"),
            prompt: prompt,
            runner: new FakeRunner());

        await InvokeAsync(catalog, "run_script");
        await InvokeAsync(catalog, "run_script");

        Assert.Single(prompt.Requests);
    }

    private static AiToolCatalog CreateCatalog(
        FakeWorkspace workspace,
        EditProposalService? edits = null,
        IAiApprovalPrompt? prompt = null,
        ISemanticService? semantic = null,
        IAiSchemaAccessor? schema = null,
        IAiScriptRunner? runner = null)
    {
        return new AiToolCatalog(
            new AiModuleOptions { MaxToolResultChars = 200 },
            workspace,
            new ApprovalGate(prompt),
            edits,
            semantic,
            schema,
            runner);
    }

    private static EditProposalService CreateEdits(FakeWorkspace workspace) =>
        new(workspace, NullLogger<EditProposalService>.Instance);

    private static async Task<string> InvokeAsync(
        AiToolCatalog catalog,
        string name,
        IDictionary<string, object?>? arguments = null)
    {
        var tool = Assert.IsAssignableFrom<AIFunction>(
            catalog.Tools.Single(item => item.Name == name));
        var result = await tool.InvokeAsync(
            arguments is null ? new AIFunctionArguments() : new AIFunctionArguments(arguments),
            CancellationToken.None);
        return result switch
        {
            string text => text,
            System.Text.Json.JsonElement element => element.GetString() ?? element.ToString(),
            null => string.Empty,
            _ => result.ToString() ?? string.Empty,
        };
    }

    private sealed class FakePrompt(AiApprovalDecision decision) : IAiApprovalPrompt
    {
        public List<AiApprovalRequest> Requests { get; } = [];

        public Task<AiApprovalDecision> RequestAsync(
            AiApprovalRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(decision);
        }
    }

    private sealed class FakeSchemaAccessor : IAiSchemaAccessor
    {
        public string? LastTable { get; private set; }

        public Task<string> GetSummaryAsync(string? table, CancellationToken cancellationToken)
        {
            LastTable = table;
            return Task.FromResult($"table:{table}");
        }
    }

    private sealed class FakeRunner : IAiScriptRunner
    {
        public int Calls { get; private set; }

        public Task<AiScriptRunResult> RunAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new AiScriptRunResult(true, "1 row"));
        }
    }

    private sealed class FakeSemanticService : ISemanticService
    {
        public Task<IReadOnlyList<DiagnosticInfo>> GetDiagnosticsAsync(
            DocumentSnapshot snapshot,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DiagnosticInfo>>(
            [
                new("CS1002", DiagnosticSeverity.Error, "; expected", 2, 5, 2, 6),
                new("CS0168", DiagnosticSeverity.Hidden, "unused", 3, 1, 3, 2),
            ]);

        public Task<IReadOnlyList<CompletionItem>> GetCompletionsAsync(
            DocumentSnapshot snapshot,
            int caret,
            CancellationToken cancellationToken,
            CompletionMode mode = CompletionMode.Auto) =>
            throw new NotSupportedException();

        public Task<QuickInfoResult?> GetQuickInfoAsync(
            DocumentSnapshot snapshot,
            int position,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DefinitionResult> GetDefinitionAsync(
            DocumentSnapshot snapshot,
            int position,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DefinitionResult> DescribeDeclarationAsync(
            DocumentSnapshot snapshot,
            string declarationId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<SignatureHelp> GetSignatureHelpAsync(
            DocumentSnapshot snapshot,
            int caret,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<RenameResult> RenameAsync(
            DocumentSnapshot snapshot,
            int position,
            string newName,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<SourceRange>> FindReferencesAsync(
            DocumentSnapshot snapshot,
            int position,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<TypeMemberInfo>> GetMembersAsync(
            DocumentSnapshot snapshot,
            int position,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<TextEdit>> FormatAsync(
            DocumentSnapshot snapshot,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<CodeFixInfo>> GetCodeFixesAsync(
            DocumentSnapshot snapshot,
            int position,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}