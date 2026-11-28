using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace LinqCode.InstructionAssistant.Startup;

/// <summary>独立工具沿用主程序设置：只读取 %APPDATA%\LinqCode\settings.json 里的 ui.theme 与 ui.culture。</summary>
internal sealed record ToolPreferences(string? Theme, string? Culture)
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LinqCode",
        "settings.json");

    public static ToolPreferences Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new ToolPreferences(null, null);
            }

            using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath));
            return document.RootElement.TryGetProperty("ui", out var ui)
                ? new ToolPreferences(ReadString(ui, "theme"), ReadString(ui, "culture"))
                : new ToolPreferences(null, null);
        }
        catch (Exception)
        {
            // 设置文件可被手工改坏；工具退回系统默认主题/语言。
            return new ToolPreferences(null, null);
        }
    }

    public static string ResolveTheme(string? setting) =>
        setting?.Trim().ToLowerInvariant() switch
        {
            "dark" => "dark",
            "light" => "light",
            _ => SystemPrefersDark() ? "dark" : "light",
        };

    public static CultureInfo ResolveCulture(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return CultureInfo.CurrentUICulture;
        }

        try
        {
            return CultureInfo.GetCultureInfo(setting);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.CurrentUICulture;
        }
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
