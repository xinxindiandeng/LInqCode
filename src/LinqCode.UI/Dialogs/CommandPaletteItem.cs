using System.Windows.Input;
using LinqCode.Localization;
using LinqCode.UI.Commands;

namespace LinqCode.UI.Dialogs;

/// <summary>命令面板的一行：标签与快捷键都来自命令注册表。</summary>
public sealed record CommandPaletteItem(string Id, string Label, string Shortcut)
{
    /// <summary>只取可执行的命令；编辑器命令在注册表里只有元数据，面板里点了也执行不了。</summary>
    public static IReadOnlyList<CommandPaletteItem> Create(CommandRegistry registry, ILocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(localizer);
        return registry.GetVisible()
            .Where(descriptor => registry.GetCommand(descriptor.Id) is not null)
            .Select(descriptor => new CommandPaletteItem(
                descriptor.Id,
                descriptor.Label ?? localizer[descriptor.LabelKey],
                FormatShortcut(descriptor.Shortcut)))
            .ToArray();
    }

    /// <summary>按显示名或命令 ID 匹配，忽略大小写；空查询全部命中。</summary>
    public bool Matches(string query) =>
        query.Length == 0
        || Label.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Id.Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>自己拼手势文本：与菜单 InputGestureText 的写法一致，也不受当前 UI 文化影响。</summary>
    private static string FormatShortcut(KeyGesture? shortcut)
    {
        if (shortcut is null)
        {
            return string.Empty;
        }

        var parts = new List<string>(4);
        if ((shortcut.Modifiers & ModifierKeys.Control) != 0)
        {
            parts.Add("Ctrl");
        }

        if ((shortcut.Modifiers & ModifierKeys.Shift) != 0)
        {
            parts.Add("Shift");
        }

        if ((shortcut.Modifiers & ModifierKeys.Alt) != 0)
        {
            parts.Add("Alt");
        }

        if ((shortcut.Modifiers & ModifierKeys.Windows) != 0)
        {
            parts.Add("Win");
        }

        parts.Add(shortcut.Key.ToString());
        return string.Join("+", parts);
    }
}
