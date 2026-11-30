namespace LinqCode.Core.Settings;

public static partial class SettingsCatalog
{
    // 搜索：分词 + 逐项匹配（键、标题、说明、分组名多字段命中）。
    /// <summary>
    /// 过滤出当前前端该显示的页面：先按绑定器支持面裁剪，再按搜索词裁剪。
    /// </summary>
    /// <param name="search">搜索词；空串表示不过滤。</param>
    /// <param name="resolve">资源键解析器；由界面传入当前语言的解析函数。</param>
    /// <param name="isSupported">该前端是否支持某条；null 表示全部支持。</param>
    /// <remarks>
    /// 命中页标题时保留整页，这样搜「外观」不会只剩「主题」一条，用户还能顺带看到同页的其他选项。
    /// </remarks>
    public static IReadOnlyList<SettingPage> Filter(
        Func<string, string> resolve,
        string? search = null,
        Func<string, bool>? isSupported = null)
    {
        ArgumentNullException.ThrowIfNull(resolve);

        var tokens = Tokenize(search);
        var pages = new List<SettingPage>(Pages.Count);

        foreach (var page in Pages)
        {
            var pageHit = MatchesText(resolve(page.TitleKey), tokens);
            var groups = new List<SettingGroup>(page.Groups.Count);

            foreach (var group in page.Groups)
            {
                var items = group.Items
                    .Where(item => isSupported?.Invoke(item.Key) != false)
                    .Where(item => tokens.Length == 0 || pageHit || MatchesItem(item, resolve, tokens))
                    .ToList();

                if (items.Count > 0)
                {
                    groups.Add(group with { Items = items });
                }
            }

            if (groups.Count > 0)
            {
                pages.Add(page with { Groups = groups });
            }
        }

        return pages;
    }

    /// <summary>把搜索词切成 token；空词或纯空白返回空数组。</summary>
    public static string[] Tokenize(string? search) =>
        string.IsNullOrWhiteSpace(search)
            ? []
            : search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool MatchesItem(SettingItem item, Func<string, string> resolve, string[] tokens)
    {
        var haystack = string.Join(
            ' ',
            resolve(item.LabelKey),
            item.HasDescription ? resolve(item.DescriptionKey!) : string.Empty,
            item.Keywords ?? string.Empty,
            item.Key);

        return MatchesText(haystack, tokens);
    }

    private static bool MatchesText(string haystack, string[] tokens)
    {
        if (tokens.Length == 0)
        {
            return true;
        }

        // 多个词按「全部命中」处理：搜「字体 大」时不该冒出只含「字体」的条目。
        foreach (var token in tokens)
        {
            if (haystack.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
        }

        return true;
    }
}
