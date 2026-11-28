using System.Globalization;

namespace LinqCode.Localization;

/// <summary>按语言加载内容文件（帮助、示例说明等）；缺失时回退英文并提示。</summary>
public sealed class ContentFallback(CultureInfo culture)
{
    private readonly CultureInfo _culture = culture ?? throw new ArgumentNullException(nameof(culture));

    public event EventHandler<LocalizationFallbackEventArgs>? FallbackUsed;

    public CultureInfo Culture => _culture;

    public string ReadAllText(string root, string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentException.ThrowIfNullOrEmpty(relativePath);

        var localized = Path.Combine(root, _culture.Name, relativePath);
        if (File.Exists(localized))
        {
            return File.ReadAllText(localized);
        }

        var neutral = Path.Combine(root, relativePath);
        if (!File.Exists(neutral))
        {
            throw new FileNotFoundException($"找不到内容文件：{relativePath}", neutral);
        }

        if (_culture.TwoLetterISOLanguageName != "en")
        {
            FallbackUsed?.Invoke(this, new LocalizationFallbackEventArgs(relativePath, _culture));
        }

        return File.ReadAllText(neutral);
    }
}
