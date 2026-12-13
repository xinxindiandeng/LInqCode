using System.IO;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Core.Queries;

namespace LinqCode.UI.Shell;

// 编辑器语义分析的编译上下文：与 Arc 的 CreateSnapshot 同口径（共用内核工厂）。
// 还原结果按「引用签名」成对缓存：签名对不上时宁可不给包，也不把旧路径配给新头部。
public sealed partial class QueryTabViewModel
{
    private string _restoredKey = string.Empty;
    private IReadOnlyList<string> _restoredReferences = Array.Empty<string>();

    /// <summary>当前文档（含正文内联 <c>#r</c>）的引用签名，用作还原结果的缓存键。</summary>
    public string ReferenceKey => ReferenceKeyFor(Document);

    /// <summary>按文档算引用签名：头部 <c>&lt;NuGetReference&gt;</c> 与内联 <c>#r</c> 都算在内。</summary>
    public static string ReferenceKeyFor(QueryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return string.Join(
            "|",
            document.EffectiveNuGetReferences.Select(reference => reference.ToString()));
    }

    /// <summary>当前签名的引用是否已还原过；切页签预还原前先看它，避免反复联网。</summary>
    public bool ReferencesRestored =>
        string.Equals(_restoredKey, ReferenceKey, StringComparison.Ordinal);

    /// <summary>接收一次还原结果；键与路径成对写入，避免读到「新键 + 旧路径」。</summary>
    public void ApplyRestoredReferences(string key, IReadOnlyList<string> references)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(references);

        _restoredKey = key;
        _restoredReferences = references;
        OnPropertyChanged(nameof(SemanticOptions));
    }

    /// <summary>
    /// 编辑器语义分析用的编译选项：头部引用 + 已还原的 NuGet 路径 + 所选 .NET 版本。
    /// </summary>
    /// <remarks>键不匹配时不给包：编辑器宁可少引用，也不按别的头部结论报错。</remarks>
    public CompileOptions SemanticOptions =>
        SemanticCompileOptions.Create(
            _document.Header,
            QueryDirectory,
            ReferencesRestored ? _restoredReferences : null);

    private string? QueryDirectory =>
        FilePath is { Length: > 0 } path ? Path.GetDirectoryName(path) : null;
}
