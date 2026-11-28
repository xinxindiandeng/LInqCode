using LinqCode.Core.Results;

namespace LinqCode.Abstractions.Results;

public sealed record FormatOptions
{
    public bool Inline { get; init; }

    public bool IsDarkTheme { get; init; }

    /// <summary>把单个对象渲染成一行横表（数据网格）；由「视图 → 结果转数据网格」开关决定。</summary>
    public bool ToGrid { get; init; }

    public int MaxDepth { get; init; } = 20;

    public int MaxElements { get; init; } = 1000;

    /// <summary>单个字符串值最多保留的字符数；防止一段超大文本同时拖垮 IPC 与 WebView。</summary>
    public int MaxStringLength { get; init; } = 1_000_000;

    /// <summary>单次 SQL 结果集最多物化的行数；超出部分不跨进程传输。</summary>
    public int MaxRows { get; init; } = 10000;

    /// <summary>单次查询最多产生的输出块数；超出后只发一条截断提示。</summary>
    public int MaxChunks { get; init; } = 100_000;

    public static FormatOptions Default { get; } = new();
}

public interface IResultsFormatter
{
    string Format(ObjectNode node, FormatOptions options);
}
