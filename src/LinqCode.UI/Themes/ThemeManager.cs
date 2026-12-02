using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;

namespace LinqCode.UI.Themes;

/// <summary>浅色/深色资源字典切换；主题名取自 settings.json 的 ui.theme。</summary>
public static class ThemeManager
{
    public const string Light = "light";
    public const string Dark = "dark";

    public static string Current { get; private set; } = Light;

    public static bool IsDark => string.Equals(Current, Dark, StringComparison.Ordinal);

    /// <summary>主题切换完成后触发，供 WebView 等非资源绑定区域刷新。</summary>
    public static event EventHandler? ThemeChanged;

    public static string Resolve(string? setting) =>
        setting?.Trim().ToLowerInvariant() switch
        {
            Dark => Dark,
            Light => Light,
            _ => SystemPrefersDark() ? Dark : Light,
        };

    public static void Apply(string theme, bool updateWindows = true)
    {
        Current = string.Equals(theme, Dark, StringComparison.OrdinalIgnoreCase) ? Dark : Light;

        if (Application.Current is { } app)
        {
            var source = new Uri(
                $"pack://application:,,,/LinqCode.UI;component/Themes/{(IsDark ? "DarkTheme" : "LightTheme")}.xaml",
                UriKind.Absolute);
            var dictionaries = app.Resources.MergedDictionaries;
            var replaced = false;
            for (var i = dictionaries.Count - 1; i >= 0; i--)
            {
                var current = dictionaries[i].Source?.OriginalString;
                if (current is not null
                    && (current.Contains("LightTheme.xaml", StringComparison.OrdinalIgnoreCase)
                        || current.Contains("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase)))
                {
                    dictionaries[i] = new ResourceDictionary { Source = source };
                    replaced = true;
                    break;
                }
            }

            if (!replaced)
            {
                dictionaries.Add(new ResourceDictionary { Source = source });
            }

            if (updateWindows)
            {
                foreach (Window window in app.Windows)
                {
                    window.ThemeMode = IsDark ? ThemeMode.Dark : ThemeMode.Light;
                }
            }
        }

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void ApplyToWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.ThemeMode = IsDark ? ThemeMode.Dark : ThemeMode.Light;
    }

    private static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception ex)
        {
            // 读不到注册表就按浅色处理，但要留下原因，避免「主题总是浅色」无从排查。
            Debug.WriteLine($"读取系统主题失败，按浅色处理：{ex}");
            return false;
        }
    }
}
