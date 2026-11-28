using System.Diagnostics;
using System.Globalization;
using System.Resources;

namespace LinqCode.Localization;

/// <summary>本地化回退事件：请求语言缺失该键，已回退英文。</summary>
public sealed class LocalizationFallbackEventArgs(string key, CultureInfo culture) : EventArgs
{
    public string Key { get; } = key;

    public CultureInfo Culture { get; } = culture;
}

/// <summary>基于 .resx 的本地化器。缺失键回退英文并告警；英文也缺失时返回键名（AC-LOC-02/03）。</summary>
public sealed class Localizer : ILocalizer
{
    private static readonly ResourceManager Resources =
        new("LinqCode.Localization.Resources.Strings", typeof(Localizer).Assembly);

    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);
    private CultureInfo _culture;

    private Localizer(CultureInfo culture) => _culture = culture;

    public CultureInfo UICulture => _culture;

    public event EventHandler? CultureChanged;

    /// <summary>中文等非英文资源缺失、已回退英文时触发（每个键只报告一次）。</summary>
    public event EventHandler<LocalizationFallbackEventArgs>? FallbackUsed;

    public string this[string key] => Resolve(key);

    public string Format(string key, params object[] args)
    {
        var format = Resolve(key);
        return args.Length == 0
            ? format
            : string.Format(CultureInfo.CurrentCulture, format, args);
    }

    public static Localizer Create(CultureInfo? culture = null) =>
        new(culture ?? CultureInfo.CurrentUICulture);

    /// <summary>切换语言。v1 由调用方提示重启生效。</summary>
    public void SetCulture(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        if (_culture.Equals(culture))
        {
            return;
        }

        _culture = culture;
        CultureChanged?.Invoke(this, EventArgs.Empty);
    }

    private string Resolve(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return key;
        }

        var value = FindExact(key);
        if (value is not null)
        {
            return value;
        }

        var fallback = Resources.GetString(key, CultureInfo.InvariantCulture);
        if (fallback is null)
        {
            ReportOnce(key, $"缺少本地化键“{key}”（{_culture.Name}），英文资源中也不存在。");
            return key;
        }

        if (!IsEnglish(_culture))
        {
            if (ReportOnce(key, $"本地化键“{key}”在“{_culture.Name}”中缺失，已回退英文。"))
            {
                FallbackUsed?.Invoke(this, new LocalizationFallbackEventArgs(key, _culture));
            }
        }
        else
        {
            ReportOnce(key, $"缺少本地化键“{key}”。");
        }

        return fallback;
    }

    /// <summary>只在当前语言的资源集中查找，避免 ResourceManager 静默回退掩盖缺键。</summary>
    private string? FindExact(string key)
    {
        foreach (var culture in Candidates())
        {
            var set = Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
            if (set?.GetString(key) is { } value)
            {
                return value;
            }
        }

        return null;
    }

    private IEnumerable<CultureInfo> Candidates()
    {
        yield return _culture;

        // zh-CN 等区域文化与 zh-Hans 是兄弟节点，需要显式补上脚本资源。
        if (_culture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase))
        {
            var script = _culture.Name.Contains("Hant", StringComparison.OrdinalIgnoreCase)
                || _culture.Name is "zh-TW" or "zh-HK" or "zh-MO"
                ? "zh-Hant"
                : "zh-Hans";
            yield return CultureInfo.GetCultureInfo(script);
        }

        for (var parent = _culture.Parent; parent is not null && !string.IsNullOrEmpty(parent.Name); parent = parent.Parent)
        {
            yield return parent;
        }
    }

    private bool ReportOnce(string key, string message)
    {
        if (!_reported.Add(key))
        {
            return false;
        }

        Trace.TraceWarning(message);
        Debug.WriteLine(message);
        return true;
    }

    private static bool IsEnglish(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase);
}
