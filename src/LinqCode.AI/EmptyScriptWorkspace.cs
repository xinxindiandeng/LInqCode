using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.AI.Safety;

namespace LinqCode.AI;

/// <summary>无 UI 环境下的空工作区；工具只返回“没有脚本”，不会误写。</summary>
internal sealed class EmptyScriptWorkspace : IScriptWorkspace
{
    public DocumentSnapshot? Current => null;

    public string? DocumentId => null;

    public int Version => 0;

    public string ContentHash => string.Empty;

    public event EventHandler? Changed
    {
        add
        {
        }
        remove
        {
        }
    }

    public Task ApplyTextAsync(string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw new AiException(
            AiErrorCodes.ProviderError,
            "当前宿主没有脚本工作区");
    }
}