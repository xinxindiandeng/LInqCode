namespace LinqCode.Core.Queries;

/// <summary>
/// 把「文件头声明的引用」与「外部还原出来的引用」合成编译器要的那一个列表。
/// </summary>
/// <remarks>
/// 【为什么要单独一层】引用有三个来源，写法各不相同：
/// <list type="bullet">
/// <item><c>&lt;Reference&gt;</c>：文件路径，可以是相对查询目录的路径（<c>libs/foo.dll</c>）。</item>
/// <item><c>&lt;GACReference&gt;</c>：.NET Framework 时代的程序集全名（<c>System.Web, Version=4.0.0.0, …</c>），
/// 在 .NET Core 上 GAC 已经不存在，只能按简单名去信任平台程序集（TPA）里找同名的实现。</item>
/// <item><c>&lt;NuGetReference&gt;</c>：还原之后才有路径，由调用方以 <c>extra</c> 传入。</item>
/// </list>
/// 合成放在编译前一处完成，两个前端与 CLI 才会得到一样的引用集；
/// 解析失败的项目**原样保留**，交给既有的 <c>Error.MissingReferences</c> 诊断指名道姓地报出来，
/// 而不是悄悄丢掉后让用户对着 CS0246 猜。
/// </remarks>
public static class HeaderReferences
{
    /// <summary>
    /// 合成引用列表：<c>Reference</c> → <c>GACReference</c>（能展开则展开）→ <c>extra</c>。
    /// </summary>
    /// <param name="header">查询文件头。</param>
    /// <param name="extra">外部还原出的路径（NuGet 等），可以传空。</param>
    /// <param name="probePaths">
    /// 额外的探测清单，用于把 GAC 全名映射到实际文件；不传则用 TPA + 应用目录。
    /// 测试靠它注入假路径，避免依赖运行环境里装了什么。
    /// </param>
    public static IReadOnlyList<string> Compose(
        QueryHeader header,
        IEnumerable<string>? extra = null,
        IReadOnlyList<string>? probePaths = null)
    {
        ArgumentNullException.ThrowIfNull(header);

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? text)
        {
            var trimmed = text?.Trim();
            // 空引用与「占位符」（头里偶尔留着 <%...%> 之类）都不该进编译器。
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('<'))
            {
                return;
            }

            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        foreach (var reference in header.References)
        {
            Add(reference);
        }

        var probe = probePaths ?? DefaultProbePaths();
        foreach (var gac in header.GacReferences)
        {
            Add(ExpandGacReference(gac, probe));
        }

        if (extra is not null)
        {
            foreach (var reference in extra)
            {
                Add(reference);
            }
        }

        return result;
    }

    /// <summary>
    /// 把 GAC 全名按简单名映射到实际文件；找不到就返回原名，让缺失诊断说清楚是哪个引用。
    /// </summary>
    public static string ExpandGacReference(string reference, IReadOnlyList<string> probePaths)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(probePaths);

        var trimmed = reference.Trim();
        if (trimmed.Length == 0)
        {
            return trimmed;
        }

        var simpleName = SimpleName(trimmed);
        if (simpleName.Length == 0)
        {
            return trimmed;
        }

        foreach (var path in probePaths)
        {
            if (string.Equals(Path.GetFileNameWithoutExtension(path), simpleName, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }
        }

        // 相对路径形态的 GAC 引用（极少见，但旧文件里出现过）：交给调用方按查询目录解析。
        return trimmed;
    }

    /// <summary>取程序集全名的简单名部分：<c>System.Web, Version=…</c> → <c>System.Web</c>。</summary>
    public static string SimpleName(string assemblyName)
    {
        var trimmed = assemblyName.Trim();
        var comma = trimmed.IndexOf(',');
        var name = comma < 0 ? trimmed : trimmed[..comma];
        return name.Trim();
    }

    /// <summary>默认探测清单：信任平台程序集 + 应用目录下的托管 dll。</summary>
    private static IReadOnlyList<string> DefaultProbePaths()
    {
        var paths = new List<string>();
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            paths.AddRange(tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        }

        try
        {
            paths.AddRange(Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"));
        }
        catch (IOException)
        {
            // 目录读不到不影响主流程：GAC 引用会退回原名，由缺失诊断报告。
        }

        return paths;
    }
}
