using System.Globalization;
using System.Text.RegularExpressions;

namespace LinqCode.PluginHost;

/// <summary>插件错误码；编号与《插件规范》§7 一致。</summary>
public static class PluginErrorCodes
{
    public const string ManifestInvalid = "PLG001";
    public const string ManifestField = "PLG002";
    public const string VersionRange = "PLG003";
    public const string ApiVersion = "PLG004";
    public const string HostVersion = "PLG005";
    public const string EntryMissing = "PLG006";
    public const string EntryType = "PLG007";
    public const string Capability = "PLG008";
    public const string Permission = "PLG009";
    public const string InitializeTimeout = "PLG010";
    public const string InitializeFailed = "PLG011";
    public const string Dependency = "PLG012";
    public const string Signature = "PLG013";
    public const string DuplicateId = "PLG014";
    public const string UnloadLeak = "PLG015";
    public const string DisabledByFailures = "PLG016";
    public const string PathEscape = "PLG017";
    public const string DescriptorMismatch = "PLG019";
    public const string ProcessStart = "PLG020";
    public const string ProcessHandshake = "PLG021";
    public const string ProcessTimeout = "PLG022";
    public const string ProcessCrashed = "PLG023";
    public const string ProcessProtocol = "PLG024";
}

/// <summary>
/// 插件版本范围：支持 `*`、精确版本、`&gt;=1.2 &lt;2.0` 与 `^1.2.0` 四种形式。
/// </summary>
public sealed class PluginVersionRange
{
    private static readonly Regex ExactPattern = new(
        @"^\d+(\.\d+){0,2}([\-+][0-9A-Za-z\.\-+]+)?$",
        RegexOptions.CultureInvariant);

    private readonly Version? _exact;
    private readonly Version? _minInclusive;
    private readonly Version? _maxExclusive;

    private PluginVersionRange(Version? exact, Version? minInclusive, Version? maxExclusive)
    {
        _exact = exact;
        _minInclusive = minInclusive;
        _maxExclusive = maxExclusive;
    }

    public static PluginVersionRange Any { get; } = new(null, null, null);

    public static bool TryParse(string? text, out PluginVersionRange range)
    {
        range = Any;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            range = Parse(text);
            return true;
        }
        catch (PluginManifestException)
        {
            return false;
        }
    }

    public static PluginVersionRange Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new PluginManifestException(PluginErrorCodes.VersionRange, "版本范围不能为空");
        }

        var value = text.Trim();
        if (value == "*")
        {
            return Any;
        }

        if (value.StartsWith('^'))
        {
            var version = ParseVersion(value[1..], text);
            return new PluginVersionRange(null, version, new Version(version.Major + 1, 0, 0));
        }

        if (value.Contains('>') || value.Contains('<'))
        {
            Version? min = null;
            Version? max = null;
            foreach (var clause in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (clause.StartsWith(">=", StringComparison.Ordinal))
                {
                    min = ParseVersion(clause[2..], text);
                }
                else if (clause.StartsWith('<'))
                {
                    max = ParseVersion(clause[1..], text);
                }
                else
                {
                    throw new PluginManifestException(PluginErrorCodes.VersionRange, $"非法版本范围：{text}");
                }
            }

            if (min is null && max is null)
            {
                throw new PluginManifestException(PluginErrorCodes.VersionRange, $"非法版本范围：{text}");
            }

            return new PluginVersionRange(null, min, max);
        }

        return new PluginVersionRange(ParseVersion(value, text), null, null);
    }

    public bool IsSatisfiedBy(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (_exact is not null)
        {
            return Normalize(version) == _exact;
        }

        var normalized = Normalize(version);
        return (_minInclusive is null || normalized >= _minInclusive) &&
               (_maxExclusive is null || normalized < _maxExclusive);
    }

    private static Version ParseVersion(string text, string original)
    {
        if (!ExactPattern.IsMatch(text))
        {
            throw new PluginManifestException(PluginErrorCodes.VersionRange, $"非法版本范围：{original}");
        }

        var core = text.Split('-', '+')[0];
        if (!Version.TryParse(core, out var version))
        {
            throw new PluginManifestException(PluginErrorCodes.VersionRange, $"非法版本：{original}");
        }

        return Normalize(version);
    }

    private static Version Normalize(Version version) =>
        new(version.Major, Math.Max(version.Minor, 0), Math.Max(version.Build, 0));

    public override string ToString() =>
        _exact is not null
            ? _exact.ToString()
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{(_minInclusive is null ? "*" : ">=" + _minInclusive)} {(_maxExclusive is null ? "*" : "<" + _maxExclusive)}");
}
