using System.Text.Json.Serialization;

namespace LinqCode.Runtime.Settings;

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

    /// <summary>左侧脚本浏览器是否显示。</summary>
    public bool ShowExplorer { get; init; } = true;

    /// <summary>底部状态栏是否显示。</summary>
    public bool ShowStatusBar { get; init; } = true;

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

    /// <summary>热重载：停止输入约 0.9 秒后自动重跑已运行过的查询。</summary>
    public bool HotReload { get; init; }

    /// <summary>新建查询的默认语言：program / statements / expression / sql。</summary>
    public string DefaultLanguage { get; init; } = "expression";

    /// <summary>光标所在行的淡色底。</summary>
    public bool HighlightCurrentLine { get; init; } = true;

    /// <summary>把空格与制表符显示成可见符号。</summary>
    public bool ShowWhitespace { get; init; }

    /// <summary>在每级缩进处画竖线。</summary>
    public bool IndentGuides { get; init; }

    /// <summary>输入开括号时自动补闭括号。</summary>
    public bool AutoCloseBrackets { get; init; } = true;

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

    /// <summary>Dump 的对象按数据网格（成员名做表头的一行横表）渲染。</summary>
    public bool ToGrid { get; init; }

    /// <summary>Dump 没写标题时，用调用表达式的文本自动生成表头。</summary>
    public bool AutoGenerateHeadings { get; init; }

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
