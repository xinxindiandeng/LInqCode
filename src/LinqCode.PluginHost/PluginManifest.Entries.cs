using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost;

// 入口形态：assembly（dll + 类型全名）与 process（可执行文件）的校验与路径解析，逃逸检查两者共用口径。
public sealed partial record PluginManifest
{

    public string ResolveEntryPath(string pluginDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginDirectory);
        var root = Path.GetFullPath(pluginDirectory);
        var entry = Path.GetFullPath(Path.Combine(root, EntryAssembly));
        var relative = Path.GetRelativePath(root, entry);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            throw new PluginManifestException(PluginErrorCodes.PathEscape, $"入口程序集逃逸插件目录：{EntryAssembly}");
        }

        return entry;
    }

    /// <summary>解析 process 插件的入口可执行文件；与程序集入口同样做目录逃逸校验。</summary>
    public string ResolveExecutablePath(string pluginDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginDirectory);
        if (string.IsNullOrWhiteSpace(EntryExecutable))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                "process 插件缺少 entryExecutable");
        }

        var root = Path.GetFullPath(pluginDirectory);
        var entry = Path.GetFullPath(Path.Combine(root, EntryExecutable));
        var relative = Path.GetRelativePath(root, entry);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            throw new PluginManifestException(
                PluginErrorCodes.PathEscape,
                $"入口可执行文件逃逸插件目录：{EntryExecutable}");
        }

        return entry;
    }

    private void ValidateAssemblyEntry()
    {
        if (string.IsNullOrWhiteSpace(EntryAssembly))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "plugin.json 缺少必填字段 entryAssembly");
        }

        if (!EntryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, $"entryAssembly 必须是 dll：{EntryAssembly}");
        }

        if (Path.IsPathRooted(EntryAssembly) ||
            EntryAssembly.Contains("..", StringComparison.Ordinal) ||
            EntryAssembly.Contains(':', StringComparison.Ordinal))
        {
            throw new PluginManifestException(PluginErrorCodes.PathEscape, $"entryAssembly 必须是插件目录内的相对路径：{EntryAssembly}");
        }

        if (string.IsNullOrWhiteSpace(EntryType) || !EntryType.Contains('.', StringComparison.Ordinal))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, $"entryType 必须是类型全名：{EntryType}");
        }
    }

    /// <summary>
    /// 进程插件的最小契约：v2 清单、只贡献命令、必须申明 process 权限。
    /// 驱动/渲染器/语言需要把宿主对象跨进程序列化，v1 明确不支持。
    /// </summary>
    private void ValidateProcessEntry()
    {
        if (ManifestVersion < CurrentManifestVersion)
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"process 插件要求 manifestVersion {CurrentManifestVersion}：{Id}");
        }

        if (!string.IsNullOrWhiteSpace(EntryAssembly) || !string.IsNullOrWhiteSpace(EntryType))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                "process 插件不应声明 entryAssembly/entryType，请改用 entryExecutable");
        }

        if (string.IsNullOrWhiteSpace(EntryExecutable))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "process 插件缺少 entryExecutable");
        }

        if (EntryExecutable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"entryExecutable 不能是 dll：{EntryExecutable}");
        }

        if (Path.IsPathRooted(EntryExecutable) ||
            EntryExecutable.Contains("..", StringComparison.Ordinal) ||
            EntryExecutable.Contains(':', StringComparison.Ordinal))
        {
            throw new PluginManifestException(
                PluginErrorCodes.PathEscape,
                $"entryExecutable 必须是插件目录内的相对路径：{EntryExecutable}");
        }

        const PluginCapabilities processSupported = PluginCapabilities.Commands;
        if ((Capabilities & ~processSupported) != PluginCapabilities.None)
        {
            throw new PluginManifestException(
                PluginErrorCodes.Capability,
                $"process 插件 v1 只支持 commands 能力：{Capabilities}");
        }

        if ((Permissions & PluginPermissions.Process) != PluginPermissions.Process)
        {
            throw new PluginManifestException(
                PluginErrorCodes.Permission,
                "process 插件必须在 permissions 中声明 process");
        }
    }
}