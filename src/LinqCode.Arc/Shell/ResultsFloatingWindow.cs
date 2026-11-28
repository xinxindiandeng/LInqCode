using Avalonia.Controls;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Shell;

/// <summary>把当前文档的输出面板镜像到第二显示器的独立窗口：两个面板共用同一份输出模型。</summary>
/// <remarks>
/// 不复制结果数据，也不另写一套渲染：窗口里就是第二个 <see cref="OutputPane"/>，
/// 主窗口里翻页/切页签，这里同步跟着变。
/// </remarks>
internal sealed class ResultsFloatingWindow : Window
{
    public ResultsFloatingWindow(OutputPanelModel output, string title)
    {
        ArgumentNullException.ThrowIfNull(output);

        Title = title;
        Width = 900;
        Height = 700;
        Content = new OutputPane { DataContext = output };
    }

    /// <summary>窗口真正打开后才拿得到 <see cref="Window.Screens"/>，所以位置在 OnOpened 里定。</summary>
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        var target = Screens.All.FirstOrDefault(screen => !screen.IsPrimary) ?? Screens.Primary;
        if (target is not null)
        {
            Position = target.WorkingArea.Position;
        }
    }
}
