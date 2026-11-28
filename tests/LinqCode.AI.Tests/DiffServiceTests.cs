using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.AI.InlineEdit;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.AI.Tests;

public sealed class DiffServiceTests
{
    [Fact]
    public void IdenticalTextHasNoHunks()
    {
        Assert.Empty(DiffService.Compute("a\nb", "a\nb"));
        Assert.Empty(DiffService.Compute(string.Empty, string.Empty));
    }

    [Fact]
    public void ReplacedLineProducesSingleHunk()
    {
        var hunks = DiffService.Compute("a\nb\nc", "a\nB\nc");

        var hunk = Assert.Single(hunks);
        Assert.Equal(1, hunk.OldStart);
        Assert.Equal(1, hunk.OldLength);
        Assert.Equal(1, hunk.NewStart);
        Assert.Equal(1, hunk.NewLength);
        Assert.Equal("b", hunk.OldText);
        Assert.Equal("B", hunk.NewText);
    }

    [Fact]
    public void InsertionIsReported()
    {
        var hunks = DiffService.Compute("a\nc", "a\nb\nc");

        var hunk = Assert.Single(hunks);
        Assert.Equal(1, hunk.OldStart);
        Assert.Equal(0, hunk.OldLength);
        Assert.Equal(1, hunk.NewStart);
        Assert.Equal(1, hunk.NewLength);
        Assert.Equal("b", hunk.NewText);
    }

    [Fact]
    public void DeletionIsReported()
    {
        var hunks = DiffService.Compute("a\nb\nc", "a\nc");

        var hunk = Assert.Single(hunks);
        Assert.Equal(1, hunk.OldStart);
        Assert.Equal(1, hunk.OldLength);
        Assert.Equal(0, hunk.NewLength);
        Assert.Equal("b", hunk.OldText);
    }

    [Fact]
    public void LargeInputFallsBackToWholeDocumentHunk()
    {
        var original = string.Join('\n', Enumerable.Range(0, 3000).Select(index => $"old{index}"));
        var proposed = string.Join('\n', Enumerable.Range(0, 3000).Select(index => $"new{index}"));

        var hunk = Assert.Single(DiffService.Compute(original, proposed));

        Assert.Equal(0, hunk.OldStart);
        Assert.Equal(3000, hunk.OldLength);
        Assert.Equal(original, hunk.OldText);
    }
}

public sealed class EditProposalServiceTests
{
    [Fact]
    public async Task AcceptAppliesProposalWhenDocumentMatches()
    {
        var workspace = new FakeWorkspace("var x = 1;");
        var service = Create(workspace);
        var proposal = CreateProposal(workspace, "var x = 2;");
        service.Publish(proposal);

        var result = await service.AcceptAsync(proposal, CancellationToken.None);

        Assert.True(result.Applied);
        Assert.Equal("var x = 2;", workspace.Current!.Document.Code);
        Assert.Null(service.Pending);
    }

    [Fact]
    public async Task StaleVersionRejectsProposal()
    {
        var workspace = new FakeWorkspace("var x = 1;");
        var service = Create(workspace);
        var proposal = CreateProposal(workspace, "var x = 2;");
        workspace.Version++;

        var result = await service.AcceptAsync(proposal, CancellationToken.None);

        Assert.False(result.Applied);
        Assert.Equal(AiErrorCodes.StaleDocument, result.ErrorCode);
        Assert.Equal("var x = 1;", workspace.Current!.Document.Code);
    }

    [Fact]
    public async Task ChangedContentRejectsProposalEvenWithSameVersion()
    {
        var workspace = new FakeWorkspace("var x = 1;");
        var service = Create(workspace);
        var proposal = CreateProposal(workspace, "var x = 2;");
        workspace.OverrideContent("var x = 3;");

        var result = await service.AcceptAsync(proposal, CancellationToken.None);

        Assert.False(result.Applied);
        Assert.Equal(AiErrorCodes.StaleDocument, result.ErrorCode);
        Assert.Equal("var x = 3;", workspace.Current!.Document.Code);
    }

    [Fact]
    public async Task RejectLeavesScriptUnchanged()
    {
        var workspace = new FakeWorkspace("var x = 1;");
        var service = Create(workspace);
        var proposal = CreateProposal(workspace, "var x = 2;");
        service.Publish(proposal);

        service.Reject(proposal);

        Assert.Null(service.Pending);
        Assert.Equal("var x = 1;", workspace.Current!.Document.Code);
        Assert.Equal(0, workspace.ApplyCount);
    }

    private static EditProposalService Create(FakeWorkspace workspace) =>
        new(workspace, NullLogger<EditProposalService>.Instance);

    private static AiEditProposal CreateProposal(FakeWorkspace workspace, string proposed) =>
        new(
            workspace.DocumentId!,
            workspace.Version,
            workspace.ContentHash,
            workspace.Current!.Document.Code,
            proposed,
            DiffService.Compute(workspace.Current!.Document.Code, proposed));
}

internal sealed class FakeWorkspace : IScriptWorkspace
{
    private string _text;

    public FakeWorkspace(string text)
    {
        _text = text;
        Current = DocumentSnapshot.FromCode(text);
    }

    public DocumentSnapshot? Current { get; private set; }

    public string? DocumentId { get; } = "doc-1";

    public int Version { get; set; } = 1;

    public string ContentHash => AiContentHash.Compute(Current?.Document.Code ?? string.Empty);

    public int ApplyCount { get; private set; }

    public event EventHandler? Changed;

    public Task ApplyTextAsync(string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ApplyCount++;
        OverrideContent(text);
        Version++;
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public void OverrideContent(string text)
    {
        _text = text;
        Current = DocumentSnapshot.FromCode(_text);
    }
}