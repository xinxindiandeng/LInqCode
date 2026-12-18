using Avalonia.Controls;
using Avalonia.Interactivity;
using LinqCode.Arc.Localization;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>帮助 → 快捷键：只列已经接上的动作，避免把「看起来有」的键也写进来。</summary>
public partial class ShortcutsDialog : Window
{
    public ShortcutsDialog()
    {
        InitializeComponent();
        Shortcuts = BuildShortcuts(ArcLocalizationHub.Current);
        DataContext = this;
    }

    public IReadOnlyList<ShortcutItem> Shortcuts { get; }

    internal static IReadOnlyList<ShortcutItem> BuildShortcuts(ILocalizer? localizer)
    {
        string T(string key, string fallback) => localizer?[key] ?? fallback;

        return
        [
            new("F5", T("Help.Shortcut.Run", "运行当前查询 / 调试会话中继续")),
            new("Ctrl+Shift+Enter", T("Help.Shortcut.RunSelection", "运行选中代码")),
            new("Ctrl+F5", T("Help.Shortcut.RunWithoutDebug", "不调试直接运行")),
            new("Alt+F5", T("Help.Shortcut.StartDebug", "开始调试")),
            new("Shift+F5", T("Help.Shortcut.CancelRun", "取消正在运行的查询")),
            new("F9", T("Help.Shortcut.ToggleBreakpoint", "切换断点")),
            new("F10 / F11 / Shift+F11", T("Help.Shortcut.Step", "单步跳过 / 单步进入 / 单步跳出")),
            new("Ctrl+F10", T("Help.Shortcut.RunToCursor", "运行到光标")),
            new("Ctrl+Shift+F10", T("Help.Shortcut.NextStatement", "设置下一语句")),
            new("Ctrl+N", T("Help.Shortcut.New", "新建标签")),
            new("Ctrl+Shift+N", T("Help.Shortcut.NewSame", "按当前语言与运行时新建标签")),
            new("Ctrl+O", T("Help.Shortcut.Open", "打开查询文件")),
            new("Ctrl+S / Ctrl+Shift+S", T("Help.Shortcut.Save", "保存 / 另存为")),
            new("Ctrl+W", T("Help.Shortcut.Close", "关闭当前标签")),
            new("Ctrl+Z / Ctrl+Y", T("Help.Shortcut.UndoRedo", "撤销 / 重做")),
            new("Ctrl+X / Ctrl+C / Ctrl+V", T("Help.Shortcut.Clipboard", "剪切 / 复制 / 粘贴")),
            new("Ctrl+A", T("Help.Shortcut.SelectAll", "全选")),
            new("Ctrl+F / F3 / Shift+F3", T("Help.Shortcut.Find", "查找 / 下一个 / 上一个")),
            new("Ctrl+H", T("Help.Shortcut.Replace", "替换")),
            new("Ctrl+G", T("Help.Shortcut.GoToLine", "转到行")),
            new("Ctrl+D", T("Help.Shortcut.DuplicateLine", "复制当前行")),
            new("Alt+Up / Alt+Down", T("Help.Shortcut.MoveLine", "上移 / 下移当前行")),
            new("Ctrl+K / Ctrl+Shift+K", T("Help.Shortcut.Snippets", "插入片段 / 用片段包裹")),
            new("Ctrl+/", T("Help.Shortcut.ToggleComment", "切换行注释")),
            new("Ctrl+Shift+F", T("Help.Shortcut.Format", "格式化文档")),
            new("Ctrl+.", T("Help.Shortcut.CodeFix", "显示代码修复")),
            new("Ctrl+Space / Ctrl+Alt+Space", T("Help.Shortcut.Completion", "补全 / 斜杠补全")),
            new("Ctrl+I", T("Help.Shortcut.QuickInfo", "快速信息")),
            new("Ctrl+B", T("Help.Shortcut.Bracify", "加括号")),
            new("Alt+D / Ctrl+Shift+L / Ctrl+U", T("Help.Shortcut.MultiCursor", "下一个匹配 / 全部匹配 / 移除上一个光标")),
            new("Alt+Left / Alt+Right", T("Help.Shortcut.Navigate", "导航后退 / 前进")),
            new("F12 / Shift+F12 / F2", T("Help.Shortcut.Definition", "转到定义 / 查找引用 / 重命名")),
            new("Ctrl+Shift+M / Ctrl+Shift+Up / Ctrl+Shift+Down", T("Help.Shortcut.Members", "转到成员 / 上一个成员 / 下一个成员")),
            new("Ctrl+]", T("Help.Shortcut.MatchingBracket", "转到匹配括号")),
            new("F8 / Shift+F8", T("Help.Shortcut.Errors", "下一个错误 / 上一个错误")),
            new("Ctrl+F2 / Ctrl+Shift+F2 / Ctrl+Alt+F2", T("Help.Shortcut.Bookmarks", "切换书签 / 下一个 / 上一个")),
            new("Ctrl+R", T("Help.Shortcut.Results", "显示 / 隐藏结果面板")),
            new("Ctrl++ / Ctrl+- / Ctrl+0", T("Help.Shortcut.FontSize", "增大 / 减小 / 重置字号")),
            new("Ctrl+Shift+P", T("Help.Shortcut.CommandPalette", "命令面板")),
            new("Ctrl+Q", T("Help.Shortcut.GlobalSearch", "全局搜索 / 命令入口")),
            new("Ctrl+Alt+I", T("Help.Shortcut.InstructionAssistant", "指令助手")),
            new("Ctrl+Alt+A", T("Help.Shortcut.AiAssistant", "AI 助手")),
            new("Ctrl+,", T("Help.Shortcut.Settings", "设置")),
            new("Shift+Alt+R", T("Help.Shortcut.ILSpy", "在 ILSpy 中打开")),
        ];
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}

public sealed record ShortcutItem(string Keys, string Description);
