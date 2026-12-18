using System.Globalization;
using LinqCode.Abstractions.Execution;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Shell;

/// <summary>工具栏“.NET”下拉的一项：本机已安装的运行时版本，按版本编译由编译器选择对应引用程序集。</summary>
/// <param name="Label">下拉里的短标签，如 <c>.NET 8.0</c>；"Auto" 表示跟随宿主。</param>
/// <param name="Version">主次版本，如 <c>8.0</c>；Auto 为 null。</param>
/// <param name="HasReferencePack">
/// 本机是否装了该版本的引用包。没有引用包时编译器只能回退到宿主引用，
/// 选它就等于"名义上选了 8.0、实际按 10.0 编译"，下拉必须如实标出来。
/// </param>
public sealed record RuntimeOption(string Label, string? Version, bool HasReferencePack = true)
{
    /// <summary>下拉显示文本：缺引用包的项直接带注记，避免用户选完才发现编译结果对不上。</summary>
    public string DisplayLabel => HasReferencePack
        ? Label
        : Label + (LocalizationHub.Current?["Catalog.NoReferencePack"] ?? "（无引用包）");

    public override string ToString() => DisplayLabel;
}

/// <summary>探测本机已安装的 .NET 运行时，用于填充工具栏运行时下拉。</summary>
/// <remarks>
/// 探测走 <see cref="RuntimeInventory"/>（目录枚举），不再起 <c>dotnet --list-runtimes</c>：
/// 后者依赖 PATH 与进程启动，一旦静默失败，下拉就只剩 "Auto"，
/// 用户看到的是"本机没装 .NET"，而实际装了十几个版本。
/// </remarks>
public static class RuntimeDetector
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
            var label = string.Create(CultureInfo.InvariantCulture, $".NET {host.Major}.{host.Minor}");
            options.Add(new RuntimeOption(
                label,
                string.Create(CultureInfo.InvariantCulture, $"{host.Major}.{host.Minor}"),
                RuntimeInventory.FindReferenceDirectory(
                    string.Create(CultureInfo.InvariantCulture, $"{host.Major}.{host.Minor}")) is not null));
        }

        return options;
    }
}
