using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Editor;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class DeclarationDialog : Window
{
    // 键盘：Esc 关窗、Backspace/Alt+← 返回。
    /// <summary><c>Alt+←</c> 返回上一屏：与浏览器/IDE 的"后退"同一个手势。</summary>
    /// <remarks>
    /// 只认 Alt 组合：单独的方向键在只读编辑器里是移动插入符，抢过来会让"翻着看"变成"退出去"。
    /// </remarks>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt && _history.Count > 0)
        {
            e.Handled = true;
            GoBack();
        }
    }
}
