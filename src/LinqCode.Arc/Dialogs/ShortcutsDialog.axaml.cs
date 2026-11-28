using Avalonia.Controls;
using Avalonia.Interactivity;

namespace LinqCode.Arc.Dialogs;

/// <summary>帮助 → 快捷键：只列已经接上的动作，避免把「看起来有」的键也写进来。</summary>
public partial class ShortcutsDialog : Window
{
    public ShortcutsDialog()
    {
        InitializeComponent();
        DataContext = this;
    }

    public IReadOnlyList<ShortcutItem> Shortcuts { get; } =
    [
        new("F5", "运行当前查询 / 调试会话中继续"),
        new("Shift+F5", "取消正在运行的查询"),
        new("Ctrl+F5", "不调试直接运行"),
        new("Ctrl+N", "新建标签"),
        new("Ctrl+Shift+N", "按当前语言与运行时新建标签"),
        new("Ctrl+W", "关闭当前标签"),
        new("Ctrl+O", "打开查询文件"),
        new("Ctrl+S / Ctrl+Shift+S", "保存 / 另存为"),
        new("Ctrl+Z / Ctrl+Y", "撤销 / 重做"),
        new("Ctrl+X / Ctrl+C / Ctrl+V", "剪切 / 复制 / 粘贴"),
        new("Ctrl+A", "全选"),
        new("Ctrl+F / F3 / Shift+F3", "查找 / 下一个 / 上一个"),
        new("Ctrl+G", "转到行"),
        new("Ctrl+D", "复制当前行"),
        new("Alt+Up / Alt+Down", "上移 / 下移当前行"),
        new("Ctrl+/", "切换行注释"),
        new("Ctrl+R", "显示 / 隐藏结果面板"),
        new("Ctrl++ / Ctrl+- / Ctrl+0", "增大 / 减小 / 重置字号"),
        new("Ctrl+Q", "全局搜索 / 命令入口"),
    ];

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}

public sealed record ShortcutItem(string Keys, string Description);
