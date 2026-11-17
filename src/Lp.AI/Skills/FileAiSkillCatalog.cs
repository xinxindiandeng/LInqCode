using System.Reflection;
using System.Text.Json;
using Lp.Abstractions.Ai;

namespace Lp.AI.Skills;

/// <summary>
/// 文件系统技能目录：内置技能来自嵌入资源，用户技能来自 DataRoot/skills。
/// 技能只提供提示词，不加载程序集，也不执行脚本。
/// </summary>
public sealed class FileAiSkillCatalog : IAiSkillCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private static readonly BuiltinSkill[] Builtins =
    [
        new(
            "sql-analysis",
            "SQL 分析",
            "解释、改写和排查 SQL，优先使用当前连接的真实 Schema。",
            "0.1.0",
            ["/sql", "/explain-sql"],
            "Lp.AI.Skills.Builtin.sql-analysis.md"),
        new(
            "linq-csharp",
            "LINQ / C# 查询",
            "编写和诊断 LINQ、C# 查询及 LINQPad 脚本。",
            "0.1.0",
            ["/linq", "/csharp"],
            "Lp.AI.Skills.Builtin.linq-csharp.md"),
        new(
            "efcore",
            "EF Core",
            "EF Core 查询、DbContext 配置、SQL 翻译与性能排查。",
            "0.1.0",
            ["/ef", "/efcore"],
            "Lp.AI.Skills.Builtin.efcore.md"),
    ];

    private readonly AiModuleOptions _options;
    private readonly string _statePath;
    private readonly object _gate = new();

    public FileAiSkillCatalog(AiModuleOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        RootDirectory = Path.Combine(options.DataRoot, "skills");
        _statePath = Path.Combine(options.DataRoot, "skills-state.json");
        Directory.CreateDirectory(RootDirectory);
    }

    public string RootDirectory { get; }

    public Task<IReadOnlyList<AiSkillInfo>> ListAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = ReadState();
        var result = new List<AiSkillInfo>(Builtins.Length + 4);
        foreach (var builtin in Builtins)
        {
            result.Add(new AiSkillInfo(
                builtin.Id,
                builtin.Name,
                builtin.Description,
                builtin.Version,
                builtin.Triggers,
                state.TryGetValue(builtin.Id, out var enabled) ? enabled : true,
                BuiltIn: true));
        }

        foreach (var directory in Directory.EnumerateDirectories(RootDirectory).Order(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = Path.GetFileName(directory);
            if (!IsSafeId(id))
            {
                continue;
            }

            var info = ReadUserSkill(id, directory, state);
            if (info is not null)
            {
                result.Add(info);
            }
        }

        return Task.FromResult<IReadOnlyList<AiSkillInfo>>(result);
    }

    public Task<string?> LoadPromptAsync(string skillId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSafeId(skillId))
        {
            return Task.FromResult<string?>(null);
        }

        var builtin = Builtins.FirstOrDefault(item =>
            string.Equals(item.Id, skillId, StringComparison.OrdinalIgnoreCase));
        if (builtin is not null)
        {
            return Task.FromResult(LoadBuiltinPrompt(builtin));
        }

        var directory = Path.Combine(RootDirectory, skillId);
        if (!Directory.Exists(directory) || !IsUnderRoot(RootDirectory, directory))
        {
            return Task.FromResult<string?>(null);
        }

        var manifest = ReadManifest(directory);
        if (manifest is null)
        {
            return Task.FromResult<string?>(null);
        }

        var promptFile = string.IsNullOrWhiteSpace(manifest.Prompt) ? "SKILL.md" : manifest.Prompt;
        var path = Path.GetFullPath(Path.Combine(directory, promptFile));
        if (!IsUnderRoot(directory, path) || !File.Exists(path) || IsReparsePoint(path))
        {
            return Task.FromResult<string?>(null);
        }

        var text = File.ReadAllText(path);
        if (text.Length > _options.MaxSkillPromptChars)
        {
            // 超限返回 null（跳过该技能）而不是抛异常：ListAsync 路径对同一文件是标 Error
            // 跳过，两处语义应一致——一个坏技能文件不能让整次 AI 对话失败。
            return Task.FromResult<string?>(null);
        }

        return Task.FromResult<string?>(text);
    }

    public Task SetEnabledAsync(string skillId, bool enabled, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSafeId(skillId) ||
            !(Builtins.Any(item => string.Equals(item.Id, skillId, StringComparison.OrdinalIgnoreCase)) ||
              Directory.Exists(Path.Combine(RootDirectory, skillId))))
        {
            throw new ArgumentException($"未知的技能：{skillId}", nameof(skillId));
        }

        lock (_gate)
        {
            var state = ReadState();
            state[skillId.ToLowerInvariant()] = enabled;
            WriteState(state);
        }

        return Task.CompletedTask;
    }

    internal static IReadOnlyList<string> BuiltinIds => Builtins.Select(item => item.Id).ToArray();

    private AiSkillInfo? ReadUserSkill(
        string id,
        string directory,
        IReadOnlyDictionary<string, bool> state)
    {
        try
        {
            if (IsReparsePoint(directory))
            {
                return new AiSkillInfo(id, id, "技能目录是符号链接，已拒绝加载。", "0.0.0", [], false, false,
                    "符号链接不能作为技能目录。");
            }

            var manifest = ReadManifest(directory);
            if (manifest is null)
            {
                return new AiSkillInfo(id, id, "缺少或无法解析 skill.json。", "0.0.0", [], false, false,
                    "缺少或无法解析 skill.json。");
            }

            var promptFile = string.IsNullOrWhiteSpace(manifest.Prompt) ? "SKILL.md" : manifest.Prompt;
            var promptPath = Path.GetFullPath(Path.Combine(directory, promptFile));
            var error = !IsUnderRoot(directory, promptPath)
                ? "prompt 路径越界。"
                : !File.Exists(promptPath)
                    ? "prompt 文件不存在。"
                    : new FileInfo(promptPath).Length > _options.MaxSkillPromptChars
                        ? $"提示词超过 {_options.MaxSkillPromptChars} 字符上限。"
                        : null;
            return new AiSkillInfo(
                id,
                string.IsNullOrWhiteSpace(manifest.Name) ? id : manifest.Name,
                manifest.Description ?? string.Empty,
                string.IsNullOrWhiteSpace(manifest.Version) ? "0.0.0" : manifest.Version,
                manifest.Triggers ?? [],
                // 与内置技能一致的缺省值：未显式禁用即启用，新放进来的 SKILL.md 才能直接生效。
                !state.TryGetValue(id, out var enabled) || enabled,
                BuiltIn: false,
                error);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AiSkillInfo(id, id, "读取技能失败。", "0.0.0", [], false, false, exception.Message);
        }
    }

    private static string? LoadBuiltinPrompt(BuiltinSkill skill)
    {
        using var stream = typeof(FileAiSkillCatalog).Assembly
            .GetManifestResourceStream(skill.ResourceName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static SkillManifest? ReadManifest(string directory)
    {
        var path = Path.Combine(directory, "skill.json");
        if (!File.Exists(path) || IsReparsePoint(path))
        {
            return null;
        }

        return JsonSerializer.Deserialize<SkillManifest>(File.ReadAllText(path), JsonOptions);
    }

    private Dictionary<string, bool> ReadState()
    {
        try
        {
            if (File.Exists(_statePath))
            {
                return JsonSerializer.Deserialize<Dictionary<string, bool>>(
                    File.ReadAllText(_statePath),
                    JsonOptions) ?? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    }

    private void WriteState(Dictionary<string, bool> state)
    {
        var temporary = _statePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temporary, _statePath, overwrite: true);
    }

    private static bool IsSafeId(string id) =>
        !string.IsNullOrWhiteSpace(id) &&
        id.Length <= 64 &&
        id.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    private static bool IsUnderRoot(string root, string path)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private sealed record BuiltinSkill(
        string Id,
        string Name,
        string Description,
        string Version,
        IReadOnlyList<string> Triggers,
        string ResourceName);

    private sealed record SkillManifest(
        string? Name,
        string? Description,
        string? Version,
        string? Prompt,
        IReadOnlyList<string>? Triggers);
}