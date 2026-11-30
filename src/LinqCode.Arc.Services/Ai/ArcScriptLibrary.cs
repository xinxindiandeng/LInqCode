using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;

namespace LinqCode.Arc.Services.Ai;

/// <summary>只读标签与内置示例；示例直接取资源管理器里已经装配好的样例。</summary>
public sealed class ArcScriptLibrary : IAiScriptLibrary
{
    private const int MaxSamples = 20;

    private readonly Func<IReadOnlyList<ArcDocument>> _documents;
    private readonly Func<ArcDocument?> _active;
    private readonly Func<IReadOnlyList<ArcSample>> _samples;

    public ArcScriptLibrary(
        Func<IReadOnlyList<ArcDocument>> documents,
        Func<ArcDocument?> active,
        Func<IReadOnlyList<ArcSample>> samples)
    {
        _documents = documents ?? throw new ArgumentNullException(nameof(documents));
        _active = active ?? throw new ArgumentNullException(nameof(active));
        _samples = samples ?? throw new ArgumentNullException(nameof(samples));
    }

    public Task<IReadOnlyList<AiOpenDocument>> ListOpenDocumentsAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var active = _active();
        IReadOnlyList<AiOpenDocument> documents = _documents()
            .Select(document => new AiOpenDocument(
                ArcScriptWorkspace.DocumentIdOf(document),
                document.Title,
                document.Code.Length,
                ReferenceEquals(document, active)))
            .ToArray();
        return Task.FromResult(documents);
    }

    public Task<string?> ReadDocumentAsync(string documentId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = _documents().FirstOrDefault(candidate =>
            string.Equals(
                ArcScriptWorkspace.DocumentIdOf(candidate),
                documentId,
                StringComparison.Ordinal));
        return Task.FromResult(document?.Code);
    }

    public Task<IReadOnlyList<AiSampleInfo>> SearchSamplesAsync(
        string query,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AiSampleInfo> matches = _samples()
            .Where(sample =>
                string.IsNullOrWhiteSpace(query) ||
                sample.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                sample.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                sample.Code.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(MaxSamples)
            .Select(sample => new AiSampleInfo(
                sample.Name,
                $"arc://samples/{sample.Name}",
                Encoding.UTF8.GetByteCount(sample.Code)))
            .ToArray();
        return Task.FromResult(matches);
    }

    public Task<string?> ReadSampleAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sample = _samples().FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(sample?.Code);
    }
}
