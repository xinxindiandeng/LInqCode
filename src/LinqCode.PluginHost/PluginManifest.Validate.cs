using System.Text.RegularExpressions;
using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost;

// 静态校验主流程：字段格式 → 版本区间 → 能力/权限 → 入口形态 → 依赖。
public sealed partial record PluginManifest
{

    public void Validate()
    {
        if (Id.Length > 100 || !Regex.IsMatch(Id, @"^[a-z0-9]+(\.[a-z0-9\-]+)+$", RegexOptions.CultureInvariant))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, $"插件 id 必须是反向域名且不超过 100 字符：{Id}");
        }

        ValidateLength(Name, 100, "name");
        ValidateLength(Publisher, 100, "publisher");
        ValidateLength(Description, 500, "description");

        if (ManifestVersion is < 1 or > CurrentManifestVersion)
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"不支持的 manifestVersion：{ManifestVersion}（宿主支持 1..{CurrentManifestVersion}）");
        }

        if (!string.Equals(Kind, AssemblyKind, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Kind, ProcessKind, StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"kind 只能是 {AssemblyKind}/{ProcessKind}：{Kind}");
        }

        if (!KnownUnloadPolicies.Contains(Unload))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"unload 只能是 manual/idle/never：{Unload}");
        }

        if (ManifestVersion == 1 && Contributions.Count > 0)
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                "v1 清单不支持 contributions，请在宿主升级后改为 manifestVersion 2");
        }

        if (ManifestVersion == 2)
        {
            ValidateContributions();
            ValidateActivation();
        }

        if (!Regex.IsMatch(Version, @"^\d+\.\d+\.\d+([\-+].+)?$", RegexOptions.CultureInvariant))
        {
            throw new PluginManifestException(PluginErrorCodes.VersionRange, $"插件 version 必须符合 SemVer：{Version}");
        }

        if (!System.Version.TryParse(ApiVersion, out _))
        {
            throw new PluginManifestException(PluginErrorCodes.VersionRange, $"apiVersion 非法：{ApiVersion}");
        }

        if (string.IsNullOrWhiteSpace(RequiresHost) || !PluginVersionRange.TryParse(RequiresHost, out _))
        {
            throw new PluginManifestException(PluginErrorCodes.HostVersion, $"requires.host 缺失或非法：{RequiresHost}");
        }

        if (string.IsNullOrWhiteSpace(RequiresRuntime))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "plugin.json 缺少 requires.runtime");
        }

        if (Capabilities == PluginCapabilities.None)
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "capabilities 至少声明 1 项");
        }

        if (IsProcess)
        {
            ValidateProcessEntry();
        }
        else
        {
            ValidateAssemblyEntry();
        }

        foreach (var dependency in Dependencies)
        {
            if (string.IsNullOrWhiteSpace(dependency.Id) || !PluginVersionRange.TryParse(dependency.VersionRange, out _))
            {
                throw new PluginManifestException(
                    PluginErrorCodes.Dependency,
                    $"依赖声明非法：{dependency.Id} {dependency.VersionRange}");
            }
        }
    }

    private static void ValidateLength(string? value, int max, string field)
    {
        if (value is not null && value.Length > max)
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, $"{field} 超过 {max} 字符");
        }
    }
}