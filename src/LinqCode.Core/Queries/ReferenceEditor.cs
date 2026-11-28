namespace LinqCode.Core.Queries;

/// <summary>对话框里的一行程序集引用；<see cref="Exists"/> 只用于提示，不阻止保存。</summary>
public sealed record ReferenceEntry(string Path, bool Exists);

/// <summary>列表绑定用的行：两前端用同一个显示模型，红字提示的判据才不会分叉。</summary>
public sealed record ReferenceRow(string Path, bool Missing);

/// <summary>
/// 「引用与属性」对话框的编辑模型：读出头部的三份清单，改完再一次性写回。
/// </summary>
/// <remarks>
/// 【为什么放在 Core】两前端要弹两个不同的对话框（WPF / Avalonia），但「路径是否相对、
/// 命名空间写法是否合法、重复项怎么去重」这些判断必须完全一致——各写一份必然分叉。
/// 这里只做纯数据处理，不碰任何界面类型；界面负责列表展示与文件选择。
/// </remarks>
public sealed class ReferenceEditor
{
    private readonly List<string> _references;
    private readonly List<string> _namespaces;
    private readonly List<string> _removedNamespaces;
    private readonly Func<string, bool> _fileExists;

    /// <summary>从文件头建模型。</summary>
    /// <param name="header">查询文件头。</param>
    /// <param name="queryDirectory">相对引用按它解析，界面上据此判断「文件在不在」。</param>
    /// <param name="fileExists">存在性判定；测试可注入，界面默认用 <see cref="File.Exists(string)"/>。</param>
    public ReferenceEditor(QueryHeader header, string? queryDirectory = null, Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(header);

        QueryDirectory = queryDirectory ?? Environment.CurrentDirectory;
        _fileExists = fileExists ?? File.Exists;
        _references = header.References.ToList();
        _namespaces = header.Namespaces.ToList();
        _removedNamespaces = header.RemoveNamespaces.ToList();
    }

    /// <summary>相对引用的基准目录。</summary>
    public string QueryDirectory { get; }

    /// <summary>程序集引用，按头部里的原始写法返回（相对路径保持相对）。</summary>
    public IReadOnlyList<ReferenceEntry> References => _references
        .Select(path => new ReferenceEntry(path, _fileExists(Resolve(path))))
        .ToList();

    /// <summary>额外导入的命名空间。</summary>
    public IReadOnlyList<string> Namespaces => _namespaces;

    /// <summary>从默认导入里排除的命名空间。</summary>
    public IReadOnlyList<string> RemovedNamespaces => _removedNamespaces;

    /// <summary>加一条程序集引用；已存在（忽略大小写）则返回 false。</summary>
    public bool AddReference(string path)
    {
        var normalized = NormalizePath(path);
        if (normalized is null || _references.Any(item => string.Equals(item, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        _references.Add(normalized);
        return true;
    }

    /// <summary>移除一条程序集引用（忽略大小写）。</summary>
    public bool RemoveReference(string path) =>
        _references.RemoveAll(item => string.Equals(item, path?.Trim(), StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>
    /// 加一条命名空间导入。会顺手从排除清单里摘掉同名项 —— 用户刚显式要它，
    /// 留着排除会让「加了却还不生效」变成难查的问题。
    /// </summary>
    public bool AddNamespace(string name)
    {
        var normalized = NormalizeNamespace(name);
        if (normalized is null)
        {
            return false;
        }

        _removedNamespaces.RemoveAll(item => string.Equals(item, normalized, StringComparison.Ordinal));
        return _namespaces.Contains(normalized, StringComparer.Ordinal)
            ? false
            : AddTo(_namespaces, normalized);
    }

    /// <summary>移除一条命名空间导入。</summary>
    public bool RemoveNamespace(string name)
    {
        var normalized = NormalizeNamespace(name);
        return normalized is not null && _namespaces.RemoveAll(item => string.Equals(item, normalized, StringComparison.Ordinal)) > 0;
    }

    /// <summary>把一条命名空间加进排除清单；它同时从导入清单里消失。</summary>
    public bool AddRemovedNamespace(string name)
    {
        var normalized = NormalizeNamespace(name);
        if (normalized is null)
        {
            return false;
        }

        _namespaces.RemoveAll(item => string.Equals(item, normalized, StringComparison.Ordinal));
        return _removedNamespaces.Contains(normalized, StringComparer.Ordinal)
            ? false
            : AddTo(_removedNamespaces, normalized);
    }

    /// <summary>从排除清单里撤回一条。</summary>
    public bool RemoveRemovedNamespace(string name)
    {
        var normalized = NormalizeNamespace(name);
        return normalized is not null
            && _removedNamespaces.RemoveAll(item => string.Equals(item, normalized, StringComparison.Ordinal)) > 0;
    }

    /// <summary>把编辑结果写回头部（原地替换三份清单，保留其它属性）。</summary>
    public void ApplyTo(QueryHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);

        header.References.Clear();
        header.References.AddRange(_references);
        header.Namespaces.Clear();
        header.Namespaces.AddRange(_namespaces);
        header.RemoveNamespaces.Clear();
        header.RemoveNamespaces.AddRange(_removedNamespaces);
    }

    /// <summary>有缺失的引用时给出提示文本（界面上染成警示色）；全在则返回 <c>null</c>。</summary>
    public string? DescribeMissing()
    {
        var missing = References.Where(entry => !entry.Exists).Select(entry => entry.Path).ToList();
        return missing.Count == 0 ? null : string.Join(Environment.NewLine, missing);
    }

    private string Resolve(string path) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(QueryDirectory, path));

    /// <summary>
    /// 路径归一：去空白、去引号（从资源管理器复制常带引号）、把绝对路径在查询目录之内改成相对写法。
    /// </summary>
    private string? NormalizePath(string? path)
    {
        // 先剥引号再修一次空白：从资源管理器「复制路径」拿到的是 "C:\x\y.dll"，
        // 直接 Trim 只能去掉引号外面的空格，里面那层还得再来一遍。
        var trimmed = path?.Trim().Trim('"').Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (!Path.IsPathRooted(trimmed))
        {
            return trimmed.Replace('\\', '/');
        }

        // 同一个目录下的引用写成相对路径，.linq 才能在别的机器上照常编译。
        try
        {
            var relative = Path.GetRelativePath(QueryDirectory, trimmed);
            return relative.StartsWith("..", StringComparison.Ordinal) ? trimmed : relative.Replace('\\', '/');
        }
        catch (ArgumentException)
        {
            return trimmed;
        }
    }

    /// <summary>
    /// 命名空间归一：允许用户直接粘 <c>using System.Text.Json;</c> 或末尾带分号的写法。
    /// 必须是点分标识符，否则返回 <c>null</c>（界面上提示写法不对，而不是写进头部留个编译错误）。
    /// </summary>
    /// <remarks>界面在「添加」按钮可用性判断上也要用它，所以是公开的。</remarks>
    public static string? NormalizeNamespace(string? name)
    {
        var trimmed = name?.Trim().TrimEnd(';').Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.StartsWith("using ", StringComparison.Ordinal))
        {
            trimmed = trimmed["using ".Length..].Trim().TrimEnd(';').Trim();
        }

        if (trimmed.StartsWith("global::", StringComparison.Ordinal))
        {
            trimmed = trimmed["global::".Length..];
        }

        if (trimmed.Length == 0)
        {
            return null;
        }

        foreach (var part in trimmed.Split('.'))
        {
            if (part.Length == 0 || !IsIdentifier(part))
            {
                return null;
            }
        }

        return trimmed;
    }

    private static bool IsIdentifier(string text)
    {
        if (!char.IsLetter(text[0]) && text[0] != '_')
        {
            return false;
        }

        return text.All(ch => char.IsLetterOrDigit(ch) || ch == '_');
    }

    private static bool AddTo(List<string> list, string value)
    {
        list.Add(value);
        return true;
    }
}
