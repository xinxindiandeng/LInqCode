using System.Text.Json;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Abstractions.Snippets;

/// <summary>
/// 用户自建片段的持久化：一份 JSON 数组，整份读、整份写。
/// </summary>
/// <remarks>
/// 用静态类而不是注入实例，是因为两端编辑器都拿不到组合根（Arc 的面板还是在 XAML 里 new 的）。
/// ponytail: 全局只认一个路径；Arc 便携模式在启动时覆盖 <see cref="FilePath"/> 即可，
/// 真有"每个工作区一套片段"的需求时再升级成按工作区解析。
/// </remarks>
public static class UserSnippetStore
{
    /// <summary>用户片段文件路径；默认落在 WPF 版的漫游目录下。</summary>
    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LinqCode",
        "snippets.json");

    /// <summary>读取用户片段；文件不存在或损坏时返回空列表（损坏文件改名留档）。</summary>
    public static IReadOnlyList<CodeSnippet> Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return [];
            }

            var json = AtomicFile.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<List<CodeSnippet>>(json, AtomicFile.JsonOptions) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // 坏文件改名留档，避免每次启动都踩同一份解析错误。
            if (File.Exists(FilePath))
            {
                AtomicFile.Backup(FilePath, "snippets");
            }

            return [];
        }
    }

    /// <summary>整份写回。写失败（只读目录、磁盘满）让异常冒给对话框兜底，不静默吞掉用户编辑。</summary>
    public static void Save(IReadOnlyList<CodeSnippet> snippets)
    {
        ArgumentNullException.ThrowIfNull(snippets);
        AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(snippets, AtomicFile.JsonOptions));
    }

    /// <summary>片段列表里的一行：快捷键 + 说明。</summary>
    public static string Format(CodeSnippet snippet)
    {
        ArgumentNullException.ThrowIfNull(snippet);
        return $"{snippet.Shortcut} — {snippet.Description}";
    }
}
