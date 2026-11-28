namespace LinqCode.Abstractions.Updates;

/// <summary>
/// 一次「检查更新」的结果。界面只认这个结构：是否可信、能否安装、逐条步骤。
/// </summary>
/// <param name="IsValid">清单可信（配置齐全 + 读取 + 验签通过）。</param>
/// <param name="CanApply">有可安装的新版本。</param>
/// <param name="IsMandatory">清单声明当前版本低于最低可运行版本。</param>
/// <param name="Version">清单里的版本号；读取失败时为空串。</param>
/// <param name="Notes">发布说明。</param>
/// <param name="Steps">逐条检查记录，便于定位是哪一步失败。</param>
/// <param name="StagedPath">下载并暂存后的版本目录；只检查时为 null。</param>
public sealed record UpdateCheckReport(
    bool IsValid,
    bool CanApply,
    bool IsMandatory,
    string Version,
    string Notes,
    IReadOnlyList<string> Steps,
    string? StagedPath = null);

/// <summary>
/// 更新客户端端口：实现放在 Runtime（需要清单验签 + 下载 + 解压），界面只依赖本契约。
/// </summary>
public interface IUpdateService
{
    /// <summary>读取清单、验签、判定版本；不下载安装包。</summary>
    Task<UpdateCheckReport> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 检查 + 下载 + 哈希校验 + 解压到 <c>versions/&lt;ver&gt;</c> 并原子写 <c>current.txt</c>。
    /// 暂存版本在下次启动时由启动守卫拉起，连续失败按 <c>previous.txt</c> 自动回退。
    /// </summary>
    Task<UpdateCheckReport> DownloadAndStageAsync(CancellationToken cancellationToken = default);
}
