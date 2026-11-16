using System.Text.Json.Serialization;

namespace Lp.Runtime.Settings;

public sealed class AppSettings
{
    public int Version { get; init; } = SettingsSchema.CurrentVersion;

    public UiSettings Ui { get; init; } = new();

    public EditorSettings Editor { get; init; } = new();

    public ExecutionSettings Execution { get; init; } = new();

    public ResultsSettings Results { get; init; } = new();

    public FilesSettings Files { get; init; } = new();

    public AiSettings Ai { get; init; } = new();

    public UpdatesSettings Updates { get; init; } = new();

    public PluginsSettings Plugins { get; init; } = new();

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; init; }
}

public static class SettingsSchema
{
    public const int CurrentVersion = 1;
}

public sealed class UiSettings
{
    public string Culture { get; init; } = "zh-Hans";

    public string Theme { get; init; } = "system";

    public double FontSize { get; init; } = 13;

    public bool RestoreLayout { get; init; } = true;

    /// <summary>运行后是否展开结果面板；false 时输出仍会生成，只是界面保持收起。</summary>
    public bool ShowResultsPanel { get; init; } = true;

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; init; }
}

public sealed class EditorSettings
{
    public string FontFamily { get; init; } = "Cascadia Mono";

    public int TabSize { get; init; } = 4;

    public bool UseSpaces { get; init; } = true;

    public bool ShowLineNumbers { get; init; } = true;

    public bool WordWrap { get; init; }

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; init; }
}

public sealed class ExecutionSettings
{
    public string Isolation { get; init; } = "process";

    public int SoftCancelMs { get; init; } = 2000;

    public int HardCancelMs { get; init; } = 5000;

    public int HostWarmCount { get; init; } = 1;

    [JsonIgnore]
    public bool ProcessIsolation => !string.Equals(Isolation, "inproc", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(Isolation, "local", StringComparison.OrdinalIgnoreCase);

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; init; }
}

public sealed class ResultsSettings
{
    public int MaxRows { get; init; } = 10000;

    public int MaxDepth { get; init; } = 20;

    public int MaxStringLength { get; init; } = 1000000;

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; init; }
}

public sealed class FilesSettings
{
    public int AutoSaveSeconds { get; init; } = 30;

    public int RecentLimit { get; init; } = 20;

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; init; }
}

public sealed class AiSettings
{
    public bool Enabled { get; init; }

    public string Provider { get; init; } = "openai-compatible";

    public string Endpoint { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public string KeyRef { get; init; } = string.Empty;

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; init; }
}

public sealed class UpdatesSettings
{
    public string Channel { get; init; } = "stable";

    public bool CheckOnStart { get; init; } = true;

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; init; }
}

public sealed class PluginsSettings
{
    public bool Enabled { get; init; } = true;

    public bool RequirePermissionConfirm { get; init; } = true;

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; init; }
}
