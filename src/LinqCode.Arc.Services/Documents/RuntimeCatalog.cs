using System.Globalization;
using LinqCode.Abstractions.Execution;
using LinqCode.Arc.Localization;

namespace LinqCode.Arc.Services.Documents;

/// <summary>工具栏「.NET」下拉的一项：本机已安装的运行时版本。</summary>
/// <param name="Label">下拉里的短标签，如 <c>.NET 8.0</c>；"Auto" 表示跟随宿主。</param>
/// <param name="Version">主次版本，如 <c>8.0</c>；Auto 为 null。</param>
/// <param name="HasReferencePack">
/// 本机是否装了该版本的引用包。没有引用包时编译器只能回退到宿主引用，
/// 选它就等于「名义上选了 8.0、实际按 10.0 编译」，下拉必须如实标出来。
/// </param>
public sealed record RuntimeOption(string Label, string? Version, bool HasReferencePack = true)
{
    /// <summary>下拉显示文本：缺引用包的项直接带注记，避免用户选完才发现编译结果对不上。</summary>
    public string DisplayLabel => HasReferencePack ? Label : Label + Loc("Catalog.NoReferencePack", "（无引用包）");

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public override string ToString() => DisplayLabel;
}

/// <summary>探测本机已安装的 .NET 运行时，用于填充工具栏运行时下拉。</summary>
/// <remarks>
/// 探测走 <see cref="RuntimeInventory"/>（目录枚举），不再起 <c>dotnet --list-runtimes</c>：
/// 后者依赖 PATH 与进程启动，一旦静默失败下拉就只剩 "Auto"，
/// 用户看到的是「本机没装 .NET」，而实际装了十几个版本。
/// <para>
/// 这段逻辑原来在 WPF 的 <c>LinqCode.UI/Shell/RuntimeDetector</c> 里；两个前端都要同一份探测结果，
/// 而它不碰任何界面类型，所以下沉到服务层，WPF 那份将来可以直接删掉。
/// </para>
/// </remarks>
public static class RuntimeCatalog
{
    private static readonly Lazy<IReadOnlyList<RuntimeOption>> Cached = new(Detect, isThreadSafe: true);

    public static IReadOnlyList<RuntimeOption> Options => Cached.Value;

    private static IReadOnlyList<RuntimeOption> Detect()
    {
        var options = new List<RuntimeOption> { new("Auto", null) };
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var installation in RuntimeInventory.Runtimes)
        {
            var label = string.Create(CultureInfo.InvariantCulture, $".NET {installation.Version}");
            if (seen.Add(label))
            {
                options.Add(new RuntimeOption(label, installation.Version, installation.HasReferencePack));
            }
        }

        if (options.Count == 1)
        {
            // 一个运行时目录都没找到（极端裁剪的机器）：至少把宿主自己的版本列出来。
            var host = Environment.Version;
            var version = string.Create(CultureInfo.InvariantCulture, $"{host.Major}.{host.Minor}");
            options.Add(new RuntimeOption(
                string.Create(CultureInfo.InvariantCulture, $".NET {version}"),
                version,
                RuntimeInventory.FindReferenceDirectory(version) is not null));
        }

        return options;
    }
}
