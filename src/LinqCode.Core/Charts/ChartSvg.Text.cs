using System.Globalization;
using System.Net;
using System.Text;

namespace LinqCode.Core.Charts;

internal sealed partial class SvgChartCanvas : IChartCanvas
{
    // 文本：位置、锚点映射、透明度属性。
    public void DrawText(
        string text,
        double x,
        double y,
        double fontSize,
        string color,
        double opacity = 1,
        ChartTextAnchor anchor = ChartTextAnchor.Start,
        bool bold = false,
        double rotateDegrees = 0)
    {
        _builder.Append("<text x=\"").Append(ChartSvg.N(x)).Append("\" y=\"").Append(ChartSvg.N(y))
            .Append("\" text-anchor=\"").Append(AnchorName(anchor)).Append("\" font-size=\"")
            .Append(ChartSvg.N(fontSize)).Append('"');
        if (bold)
        {
            _builder.Append(" font-weight=\"600\"");
        }

        _builder.Append(" fill=\"").Append(ChartSvg.Esc(color)).Append('"');
        AppendOpacity("opacity", opacity);
        if (rotateDegrees != 0)
        {
            _builder.Append(" transform=\"rotate(").Append(ChartSvg.N(rotateDegrees)).Append(' ')
                .Append(ChartSvg.N(x)).Append(' ').Append(ChartSvg.N(y)).Append(")\"");
        }

        _builder.Append('>').Append(ChartSvg.Esc(text)).Append("</text>");
    }

    private static string AnchorName(ChartTextAnchor anchor) => anchor switch
    {
        ChartTextAnchor.Middle => "middle",
        ChartTextAnchor.End => "end",
        _ => "start",
    };

    /// <summary>透明度只在需要时写：属性越多、标记越长，WebView 里一次性插入大文档越慢。</summary>
    private void AppendOpacity(string name, double opacity)
    {
        if (opacity is > 0 and < 1)
        {
            _builder.Append(' ').Append(name).Append("=\"").Append(ChartSvg.N(opacity)).Append('"');
        }
    }
}
