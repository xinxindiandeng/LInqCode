using LinqCode.Abstractions.Plugins;
using LinqCode.Extensibility;

namespace LinqCode.PluginHost.Loading;

/// <summary>
/// 插件文件系统：DataFolder/TempFolder 始终可读写；
/// 其他路径需要 fileRead/fileWrite 权限，且当前版本没有授权目录，一律拒绝。
/// </summary>
internal sealed class PluginFileSystem : IPluginFileSystem
{
    private readonly string[] _dataRoots;
    private readonly PluginPermissions _granted;

    public PluginFileSystem(string dataFolder, string tempFolder, PluginPermissions granted)
    {
        _dataRoots = new[] { dataFolder, tempFolder }
            .Where(root => !string.IsNullOrWhiteSpace(root))
            .Select(Path.GetFullPath)
            .ToArray();
        _granted = granted;
    }

    public bool CanAccess(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        string normalized;
        try
        {
            normalized = Path.GetFullPath(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return _dataRoots.Any(root => IsInside(root, normalized));
    }

    public string ReadAllText(string fullPath)
    {
        EnsureAccess(fullPath, PluginPermissions.FileRead, "fileRead");
        return File.ReadAllText(fullPath);
    }

    public async Task<string> ReadAllTextAsync(string fullPath, CancellationToken cancellationToken)
    {
        EnsureAccess(fullPath, PluginPermissions.FileRead, "fileRead");
        return await File.ReadAllTextAsync(fullPath, cancellationToken).ConfigureAwait(false);
    }

    public void WriteAllText(string fullPath, string contents)
    {
        EnsureAccess(fullPath, PluginPermissions.FileWrite, "fileWrite");
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, contents);
    }

    public async Task WriteAllTextAsync(string fullPath, string contents, CancellationToken cancellationToken)
    {
        EnsureAccess(fullPath, PluginPermissions.FileWrite, "fileWrite");
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, contents, cancellationToken).ConfigureAwait(false);
    }

    public IReadOnlyList<string> EnumerateFiles(string directory, string pattern, bool recursive)
    {
        EnsureAccess(directory, PluginPermissions.FileRead, "fileRead");
        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        return Directory.EnumerateFiles(directory, pattern, option)
            .Where(CanAccess)
            .ToArray();
    }

    private void EnsureAccess(string fullPath, PluginPermissions permission, string permissionName)
    {
        if (CanAccess(fullPath))
        {
            return;
        }

        if ((_granted & permission) != permission)
        {
            throw new PluginPermissionException(permissionName, $"插件未获得 {permissionName} 权限");
        }

        throw new PluginPermissionException(permissionName, $"插件不允许访问路径：{fullPath}");
    }

    private static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) &&
               !relative.StartsWith("..", StringComparison.Ordinal) &&
               !relative.Equals("..", StringComparison.Ordinal);
    }
}
