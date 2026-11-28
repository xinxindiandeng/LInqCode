namespace LinqCode.Abstractions.Semantic;

public sealed record RenameResult(bool Success, IReadOnlyList<TextEdit> Edits, string? ErrorMessage = null)
{
    public static RenameResult Failure(string message) => new(false, Array.Empty<TextEdit>(), message);
}
