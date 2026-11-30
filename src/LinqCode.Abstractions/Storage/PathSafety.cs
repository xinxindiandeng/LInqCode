namespace LinqCode.Abstractions.Storage;

/// <summary>
/// 路径安全判定。这些检查都写在「拒绝越权写入 / 拒绝跟随链接」的入口上，
/// 复制六份时最容易分叉出两种语义——其中一份漏了存在性判断，对不存在的路径会直接抛异常。
/// </summary>
public static class PathSafety
{
    /// <summary>
    /// 是否符号链接 / 目录联接（reparse point）。
    /// 不存在的路径一律判 false，而不是让 <see cref="File.GetAttributes(string)"/> 抛
    /// <see cref="FileNotFoundException"/> —— 调用方普遍写成 <c>if (IsReparsePoint(p)) throw</c>，
    /// 缺失保护时「文件不存在」会被误报成安全异常。
    /// </summary>
    public static bool IsReparsePoint(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return false;
        }

        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// <paramref name="path"/> 是否严格位于 <paramref name="root"/> 之下（不含 root 自身）。
    /// </summary>
    /// <remarks>
    /// 三个 AI 存储（记忆 / 会话 / 技能）各自抄过一份同实现，语义已经开始分叉——
    /// 收敛到这里，改一处就都改。原实现有三处共性问题，都在本方法内统一修掉：
    /// <list type="number">
    /// <item>
    /// 硬编码 <see cref="StringComparison.OrdinalIgnoreCase"/>。Windows / macOS 默认不敏感，
    /// 但 Linux 的文件系统敏感：<c>/root/SECRET</c> 会被判成 <c>/root/secret</c> 的子路径，
    /// 等于把越界判定反过来用了。这里按平台选比较器。
    /// </item>
    /// <item>
    /// <see cref="Path.GetFullPath(string)"/> 对含 <c>\0</c>、超长、非法格式的输入会抛异常。
    /// 调用方全是 <c>if (!IsUnderRoot(..)) throw</c> 的形状，抛出去等于把安全判定变成崩溃点，
    /// 所以这里吞掉并判 false（安全侧）。
    /// </item>
    /// <item>
    /// 前缀比较必须带上分隔符：否则 <c>C:\data\ab</c> 会被 <c>C:\data\a</c> 认作子路径。
    /// </item>
    /// </list>
    /// <para>
    /// 注意：本方法**不解析符号链接**（<see cref="Path.GetFullPath(string)"/> 只做词法规整）。
    /// 「root 内的链接指向 root 外」这种绕法要靠调用点另加 <see cref="IsReparsePoint(string)"/>
    /// 兜住——需要两条判定都成立，缺一条就漏。
    /// </para>
    /// </remarks>
    public static bool IsUnderRoot(string root, string path)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string fullRoot;
        string fullPath;
        try
        {
            fullRoot = Path.GetFullPath(root);
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        // 两侧都去掉尾分隔符再比：GetFullPath 会保留输入自带的尾分隔符，
        // 不归一化的话 "/a/b" 判 false、"/a/b/" 判 true —— 同一个目录两种答案。
        var normalizedPath = fullPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        if (normalizedPath.Length == 0)
        {
            // 只剩分隔符说明 path 就是文件系统根，而 root 不可能是「根之下」的东西。
            return false;
        }

        // 补上分隔符再比前缀：不补的话 "/data" 与 "/data-other" 的公共前缀会造成误判。
        var prefix = fullRoot.TrimEnd(
                         Path.DirectorySeparatorChar,
                         Path.AltDirectorySeparatorChar)
                     + Path.DirectorySeparatorChar;

        return normalizedPath.StartsWith(prefix, PathComparison);
    }

    /// <summary>
    /// 路径比较器：跟随文件系统的大小写敏感性。
    /// macOS 的 APFS 允许建敏感卷，但那是个例；默认盘不敏感，按不敏感处理才与实际行为一致。
    /// </summary>
    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
}
