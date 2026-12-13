using LinqCode.Abstractions.NuGet;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

/// <summary>引用解析只需要写状态栏。</summary>
internal interface IReferenceHost
{
    string StatusText { get; set; }
}

internal sealed record ReferenceServices(
    IPackageRestorer? Restorer,
    ILocalizer Localizer,
    IErrorReporter Reporter);

/// <summary>运行/调试共用的引用解析：合并 <c>#r</c> 与 NuGet 还原结果。</summary>
internal sealed class ReferenceResolver
{
    private readonly IReferenceHost _host;
    private readonly ReferenceServices _services;

    public ReferenceResolver(IReferenceHost host, ReferenceServices services)
    {
        _host = host;
        _services = services;
    }

    public async Task<IReadOnlyList<string>?> ResolveAsync(
        QueryTabViewModel tab,
        QueryDocument document,
        CancellationToken cancellationToken)
    {
        // 编辑器里可能刚改过 #: 指令：运行前按当前代码重新同步头部（Apply 幂等，会去重警告）。
        if (document.IsFileBasedApp || !document.HadHeader)
        {
            FileBasedAppDirectives.Apply(document.Header, document.Code);
        }

        // 与 Arc / CLI 同口径：<Reference> 与 <GACReference> 的合成交给运行时那一份实现。
        var references = HeaderReferences.Compose(document.Header).ToList();
        // 还原范围含正文里内联的 #r "nuget:…"（由 QueryDocument 统一并入生效引用）。
        var packages = document.EffectiveNuGetReferences;
        if (packages.Count == 0)
        {
            // 头部已无包：把编辑器里的旧还原结果一并清掉，避免语义分析还按上一版头部报错。
            tab.ApplyRestoredReferences(QueryTabViewModel.ReferenceKeyFor(document), Array.Empty<string>());
            return references;
        }

        if (_services.Restorer is null)
        {
            tab.AddChunk(ResultChunkFactory.Text(
                tab,
                _services.Localizer.Format(
                    "Error.NuGetUnavailable",
                    string.Join(", ", packages))));
            return references;
        }

        var restore = packages
            .Select(reference => new PackageRef(reference.Id, reference.Version ?? string.Empty))
            .ToArray();

        try
        {
            _host.StatusText = _services.Localizer["Status.Restoring"];
            var restored = await _services.Restorer.RestoreAsync(restore, cancellationToken).ConfigureAwait(true);
            // 顺手缓存给编辑器：语义分析的引用集必须和这次编译一致。
            tab.ApplyRestoredReferences(QueryTabViewModel.ReferenceKeyFor(document), restored);
            references.AddRange(restored);
            return references;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var reportId = _services.Reporter.Report(ex, "NuGetRestore");
            tab.AddChunk(ResultChunkFactory.Error(
                tab,
                _services.Localizer["Error.NuGetFailed"],
                $"{ex.Message} (Report {reportId})",
                ex.ToString(),
                ResultChunkFactory.UiError.NuGetFailed));
            _host.StatusText = _services.Localizer["Error.NuGetFailed"];
            return null;
        }
    }
}
