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
    // 呈现：渲染声明文本、估算窗口高度、复制到剪贴板。
    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Viewer.Text);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // 剪贴板被别的进程占着时会抛 COMException，弹窗报错比"什么也没发生"更烦。
        }
    }

    // ---- 渲染 ----

    /// <summary>
    /// 把一份 <see cref="DefinitionResult"/> 画到窗口上（首屏与每次导航都走这里）。
    /// </summary>
    /// <remarks>
    /// 高度每次按新内容重估：成员视图常常只有一行，若沿用上一屏的 760 高，
    /// 用户看到的是"点了一下，内容没了"，其实内容就在顶上那一行。
    /// </remarks>
    private void Render(DefinitionResult result)
    {
        _current = result;
        Title = result.Title;
        TitleText.Text = result.Title;
        MetaText.Text = DescribeMeta(result);
        Height = EstimateHeight(result);

        _summary = result.Documentation ?? string.Empty;
        SummaryText.Text = _summary;
        SummaryText.Visibility = _summary.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // 换内容后旧的悬停态必须清掉：锚点偏移是按上一份文本算的，留着会画到别的行上。
        _hoverTag = null;
        _link.Clear();
        Viewer.TextArea.Cursor = Cursors.IBeam;
        HoverText.Text = string.Empty;
        HoverText.Visibility = Visibility.Collapsed;

        Viewer.Text = result.Declaration;
        Viewer.ScrollToHome();
        BackButton.IsEnabled = _history.Count > 0;
    }

    /// <summary>按行数估算初始高度：约 18 px/行 + 头部与按钮区，夹在 [260, 760] 之间。</summary>
    /// <remarks>
    /// 用估算而不是 <c>SizeToContent</c>：那个属性只对"窗口刚开始显示"生效，
    /// 而 AvalonEdit 的行高要等布局完成才知道，配合起来会出现窗口先小后跳的闪烁。
    /// </remarks>
    private static double EstimateHeight(DefinitionResult result)
    {
        var lines = 1;
        foreach (var character in result.Declaration)
        {
            if (character == '\n')
            {
                lines++;
            }
        }

        return Math.Clamp((lines * 18) + 150, 260, 760);
    }
}
