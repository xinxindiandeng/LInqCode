using System.Reflection;
using System.Text.Json;

namespace LinqCode.Core.Instructions;

/// <summary>指令目录：内置 JSON 只读，按助记符/说明检索；新增条目无需改代码。</summary>
public sealed class InstructionCatalog
{
    private const string ResourcePrefix = "LinqCode.Core.Instructions.Data.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Lazy<InstructionCatalog> DefaultCatalog = new(LoadEmbedded);

    private readonly InstructionEntry[] _entries;

    private InstructionCatalog(InstructionEntry[] entries) => _entries = entries;

    public static InstructionCatalog Default => DefaultCatalog.Value;

    public IReadOnlyList<InstructionEntry> Entries => _entries;

    public static InstructionCatalog Create(IEnumerable<InstructionEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var array = entries.ToArray();
        var duplicates = array
            .GroupBy(entry => (entry.Set, entry.Mnemonic), StringTupleComparer.Instance)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key.Set}:{group.Key.Mnemonic}")
            .ToArray();

        if (duplicates.Length > 0)
        {
            throw new InvalidOperationException($"指令目录存在重复项: {string.Join(", ", duplicates)}");
        }

        return new InstructionCatalog(array);
    }

    /// <summary>合并解析若干 JSON 文档；文档格式与内置数据一致，便于以后外挂数据源。</summary>
    public static InstructionCatalog FromJson(IEnumerable<string> jsonDocuments)
    {
        ArgumentNullException.ThrowIfNull(jsonDocuments);
        var entries = new List<InstructionEntry>();
        foreach (var json in jsonDocuments)
        {
            entries.AddRange(ParseDocument(json));
        }

        return Create(entries);
    }

    /// <summary>
    /// 空查询返回当前集合全部条目；否则按助记符精确/前缀/包含、分类包含、全文包含排序。
    /// 多个关键字要求全部命中。
    /// </summary>
    public IReadOnlyList<InstructionEntry> Search(string? query, InstructionSet? set = null)
    {
        var text = query?.Trim() ?? string.Empty;
        var tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var matches = new List<(InstructionEntry Entry, int Score)>();
        foreach (var entry in _entries)
        {
            if (set is { } selected && entry.Set != selected)
            {
                continue;
            }

            var score = Score(entry, text, tokens);
            if (score >= 0)
            {
                matches.Add((entry, score));
            }
        }

        matches.Sort(static (left, right) =>
        {
            var byScore = left.Score.CompareTo(right.Score);
            return byScore != 0
                ? byScore
                : string.Compare(left.Entry.Mnemonic, right.Entry.Mnemonic, StringComparison.OrdinalIgnoreCase);
        });

        return matches.Select(static match => match.Entry).ToArray();
    }

    public InstructionEntry? Find(string mnemonic, InstructionSet? set = null) =>
        _entries.FirstOrDefault(entry =>
            (set is null || entry.Set == set)
            && (string.Equals(entry.Mnemonic, mnemonic, StringComparison.OrdinalIgnoreCase)
                || entry.Aliases.Contains(mnemonic, StringComparer.OrdinalIgnoreCase)));

    /// <summary>把示例拆成一条条机器指令，并用目录里的说明或行尾注释逐行讲解。</summary>
    public IReadOnlyList<InstructionExampleLine> ExplainExample(InstructionEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var lines = new List<InstructionExampleLine>();
        var normalized = entry.Example.Replace("\r\n", "\n", StringComparison.Ordinal);
        foreach (var raw in normalized.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0
                || line.StartsWith("//", StringComparison.Ordinal)
                || line.StartsWith(';')
                || line.StartsWith('#'))
            {
                continue;
            }

            // 跳过 SKIP:、CASE0: 这类单独成行的跳转标签。
            if (line.EndsWith(':') && line.IndexOfAny([' ', '\t']) < 0)
            {
                continue;
            }

            var (code, comment) = SplitComment(line);
            code = StripInstructionPrefixes(code);
            var mnemonic = ReadMnemonic(code);
            if (mnemonic.Length == 0)
            {
                continue;
            }

            var explanation = comment ?? Find(mnemonic, entry.Set)?.Summary;
            if (!string.IsNullOrWhiteSpace(explanation))
            {
                lines.Add(new InstructionExampleLine(code, explanation));
            }
        }

        return lines;
    }

    private static readonly string[] InstructionPrefixes = ["repne ", "repe ", "rep ", "lock "];

    private static string StripInstructionPrefixes(string code)
    {
        var text = code.TrimStart();
        foreach (var prefix in InstructionPrefixes)
        {
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return text[prefix.Length..].TrimStart();
            }
        }

        return text;
    }

    private static (string Code, string? Comment) SplitComment(string line)
    {
        var index = line.IndexOf(';');
        if (index >= 0)
        {
            return (line[..index].TrimEnd(), Trimmed(line[(index + 1)..]));
        }

        index = line.IndexOf("//", StringComparison.Ordinal);
        return index >= 0
            ? (line[..index].TrimEnd(), Trimmed(line[(index + 2)..]))
            : (line, null);
    }

    private static string? Trimmed(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static string ReadMnemonic(string code)
    {
        var end = code.IndexOfAny([' ', '\t', ',']);
        return end < 0 ? code : code[..end];
    }

    private static int Score(InstructionEntry entry, string text, string[] tokens)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        foreach (var token in tokens)
        {
            if (!entry.SearchText.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return -1;
            }
        }

        if (string.Equals(entry.Mnemonic, text, StringComparison.OrdinalIgnoreCase)
            || entry.Aliases.Contains(text, StringComparer.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (entry.Mnemonic.StartsWith(text, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (entry.Mnemonic.Contains(text, StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (entry.Category.Contains(text, StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        return 4;
    }

    private static InstructionCatalog LoadEmbedded()
    {
        var assembly = typeof(InstructionCatalog).Assembly;
        var entries = new List<InstructionEntry>();
        entries.AddRange(LoadDocument(assembly, InstructionSet.Il, "il.json"));
        entries.AddRange(LoadDocument(assembly, InstructionSet.X64, "x64.json"));
        return Create(entries);
    }

    private static IEnumerable<InstructionEntry> LoadDocument(
        Assembly assembly,
        InstructionSet set,
        string fileName)
    {
        var resourceName = ResourcePrefix + fileName;
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"缺少内置指令数据: {resourceName}");
        using var document = JsonDocument.Parse(stream);
        return ParseEntries(document.RootElement, set);
    }

    private static IEnumerable<InstructionEntry> ParseDocument(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ParseEntries(document.RootElement, set: null);
    }

    private static InstructionEntry[] ParseEntries(JsonElement root, InstructionSet? set)
    {
        var documentSet = set ?? ParseSet(root.GetProperty("set").GetString());
        if (!root.TryGetProperty("instructions", out var instructions))
        {
            throw new InvalidOperationException("指令数据缺少 instructions 数组");
        }

        return instructions
            .EnumerateArray()
            .Select(record => new InstructionEntry(
                documentSet,
                record.GetProperty("mnemonic").GetString() ?? string.Empty,
                record.GetProperty("category").GetString() ?? string.Empty,
                record.GetProperty("summary").GetString() ?? string.Empty,
                record.GetProperty("description").GetString() ?? string.Empty,
                record.GetProperty("syntax").GetString() ?? string.Empty,
                record.GetProperty("example").GetString() ?? string.Empty,
                record.GetProperty("pseudocode").GetString() ?? string.Empty,
                record.TryGetProperty("notes", out var notes) ? notes.GetString() : null,
                record.TryGetProperty("aliases", out var aliases)
                    ? aliases.EnumerateArray().Select(alias => alias.GetString() ?? string.Empty).ToArray()
                    : null))
            .ToArray();
    }

    private static InstructionSet ParseSet(string? value) => value?.ToLowerInvariant() switch
    {
        "il" => InstructionSet.Il,
        "x64" => InstructionSet.X64,
        _ => throw new InvalidOperationException($"未知指令集: {value}"),
    };

    private sealed class StringTupleComparer : IEqualityComparer<(InstructionSet Set, string Mnemonic)>
    {
        public static StringTupleComparer Instance { get; } = new();

        public bool Equals((InstructionSet Set, string Mnemonic) x, (InstructionSet Set, string Mnemonic) y) =>
            x.Set == y.Set && string.Equals(x.Mnemonic, y.Mnemonic, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((InstructionSet Set, string Mnemonic) obj) =>
            HashCode.Combine(obj.Set, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Mnemonic));
    }
}
