using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost;


public sealed class PluginManifestException : Exception
{
    public PluginManifestException(string message)
        : this(PluginErrorCodes.ManifestField, message)
    {
    }

    public PluginManifestException(string message, Exception innerException)
        : this(PluginErrorCodes.ManifestField, message, innerException)
    {
    }

    public PluginManifestException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public PluginManifestException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}

public sealed record PluginDependency(string Id, string VersionRange);

/// <summary>清单声明的贡献点；kind 必须与插件能力匹配，命令贡献携带本地化键。</summary>
public sealed record PluginContribution(
    string Kind,
    string Id,
    string? TextKey = null,
    string? DisplayName = null);
