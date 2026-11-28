using System.Globalization;

namespace LinqCode.UI.Dialogs;

/// <summary>侧栏列表项：把会话投影折算成「标题 + 一行说明」，供 DataTemplate 直接绑定。</summary>
internal sealed record AiSessionListItem(string Id, string Title, string Subtitle, bool IsCurrent)
{
    public static AiSessionListItem From(AiChatSessionEntry entry, string subtitleFormat) =>
        new(
            entry.Id,
            entry.Title,
            AiSessionText.Summarize(entry.UpdatedAt, entry.TurnCount, subtitleFormat),
            entry.IsCurrent);
}

/// <summary>侧栏文案：时间一律换算到本地时区再显示，格式串来自资源文件。</summary>
internal static class AiSessionText
{
    public static string Summarize(
        DateTimeOffset updatedAt,
        int turnCount,
        string format,
        CultureInfo? culture = null) =>
        string.Format(culture ?? CultureInfo.CurrentCulture, format, updatedAt.ToLocalTime(), turnCount);
}
