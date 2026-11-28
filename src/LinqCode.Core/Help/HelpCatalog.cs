namespace LinqCode.Core.Help;

/// <summary>
/// 一条帮助主题：标题与正文都走本地化键，<paramref name="LiteralSuffix"/> 用于追加不需要翻译的原文
/// （目前只有命令行用法，来自 <see cref="CommandLineHelp.UsageText"/>）。
/// </summary>
public sealed record HelpTopic(
    string Id,
    string TitleKey,
    string BodyKey,
    string Keywords,
    string? LiteralSuffix = null);

/// <summary>
/// 内置帮助目录：内容全部自研、离线可用，不读取参考实现的文档，也不访问网络。
/// 判定（搜索、正文拼接）放在内核，WPF 与 Avalonia 两端的帮助窗口共用同一份结果。
/// </summary>
public static class HelpCatalog
{
    /// <summary>目录顺序即菜单里的展示顺序。</summary>
    public static IReadOnlyList<HelpTopic> Topics { get; } =
    [
        new("start", "Help.Topic.Start.Title", "Help.Topic.Start.Body",
            "入门 快速开始 getting started quick start 查询 运行 run f5 dump"),
        new("languages", "Help.Topic.Languages.Title", "Help.Topic.Languages.Body",
            "语言 查询类型 program statements expression sql 切换 language"),
        new("connections", "Help.Topic.Connections.Title", "Help.Topic.Connections.Body",
            "连接 数据库 connection sqlite sql server schema 密码 password"),
        new("results", "Help.Topic.Results.Title", "Help.Topic.Results.Body",
            "结果 表格 图表 result grid chart 分屏 导出 export csv svg png"),
        new("debugging", "Help.Topic.Debugging.Title", "Help.Topic.Debugging.Body",
            "调试 debug 断点 breakpoint 步进 step 调用栈 stack 监视 watch"),
        new("ai", "Help.Topic.Ai.Title", "Help.Topic.Ai.Body",
            "ai 助手 补全 completion 修复 fix 提示词 prompt 密钥 key"),
        new("cli", "Help.Topic.Cli.Title", "Help.Topic.Cli.Body",
            "命令行 cli lprun 参数 options 脚本执行", CommandLineHelp.UsageText),
        new("privacy", "Help.Topic.Privacy.Title", "Help.Topic.Privacy.Body",
            "隐私 privacy 数据 遥测 telemetry 凭据 credential 脱敏 redaction"),
        new("whatsnew", "Help.Topic.WhatsNew.Title", "Help.Topic.WhatsNew.Body",
            "新增 更新 what's new 版本 version 功能 features"),
    ];

    /// <summary>按 Id 取主题；未知 Id 返回 null（菜单传错时退到「全部主题」而不是抛异常）。</summary>
    public static HelpTopic? Find(string? id) =>
        string.IsNullOrEmpty(id) ? null : Topics.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// 搜索标题、正文与关键词（大小写不敏感）。<paramref name="text"/> 是本地化取值函数，
    /// 传 null 时用键名本身兜底，保证缺词也能命中。
    /// </summary>
    public static IReadOnlyList<HelpTopic> Search(string? query, Func<string, string?>? text = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Topics;
        }

        var needle = query.Trim();
        return Topics
            .Where(topic => Matches(topic, needle, text))
            .ToArray();
    }

    /// <summary>取主题正文：本地化正文 + 可选的原文后缀（命令行用法）。</summary>
    public static string ResolveBody(HelpTopic topic, Func<string, string?>? text = null)
    {
        ArgumentNullException.ThrowIfNull(topic);
        var body = Resolve(text, topic.BodyKey);
        return string.IsNullOrEmpty(topic.LiteralSuffix)
            ? body
            : body + Environment.NewLine + Environment.NewLine + topic.LiteralSuffix;
    }

    private static bool Matches(HelpTopic topic, string needle, Func<string, string?>? text) =>
        Contains(Resolve(text, topic.TitleKey), needle)
        || Contains(Resolve(text, topic.BodyKey), needle)
        || Contains(topic.Keywords, needle)
        || Contains(topic.LiteralSuffix, needle);

    private static string Resolve(Func<string, string?>? text, string key) =>
        (text?.Invoke(key) ?? key);

    private static bool Contains(string? haystack, string needle) =>
        haystack is not null && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
}
