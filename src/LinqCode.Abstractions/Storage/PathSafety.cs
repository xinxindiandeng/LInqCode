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
}
