using System.Globalization;

namespace LinqCode.Core.Results;

/// <summary>结果区的一条滚动动作（对应参考实现的「Scroll Results …」命令族）。</summary>
/// <remarks>
/// 这里只列「意图」，不含像素：一个动作滚多远，取决于跑在哪个宿主上
/// （WPF 端的结果页是 WebView 里的 HTML 文档，Arc 端是原生 <c>ScrollViewer</c>）。
/// 换算规则统一在 <see cref="ResultScroll.Measure"/>，两端各自把像素交给自己的宿主。
/// </remarks>
public enum ResultScrollAction
{
    LineUp,
    LineDown,
    Left,
    Right,
    HalfPageUp,
    HalfPageDown,
    PageUp,
    PageDown,
    ToStart,
    ToEnd,
}

/// <summary>
/// 结果滚动的几何口径：一次「滚一行 / 半页 / 一页」到底是多远。
/// </summary>
/// <remarks>
/// 坑在于「一页」的两种算法：滚整屏会让上一屏最后一行成为下一屏第一行之外的内容，
/// 读者眼睛要自己找接续点；留一行重叠（<c>viewport - lineHeight</c>）才是编辑器的通行做法。
/// 两个前端各写一遍，必有一个写成整屏 —— 所以这里有唯一一份。
/// </remarks>
public static class ResultScroll
{
    /// <summary>垂直滚动一行的高度（CSS px / 设备无关像素）。</summary>
    /// <remarks>
    /// 用常量而不是问页面「你的一行多高」：<c>getComputedStyle</c> 拿到的是字体的行高，
    /// 结果页里还有表格单元格内边距、<c>pre</c> 的换行，不同块相差好几像素。
    /// 固定 20 与编辑器的行高同量级，「滚一行」在两端视觉上才一致。
    /// </remarks>
    public const double LineHeight = 20;

    /// <summary>横向滚动一步的宽度：结果页里最宽的是表格列，按一列的量级取。</summary>
    public const double ColumnWidth = 48;

    /// <summary>
    /// 换算成本端要滚动的像素（正值 = 向下 / 向右）。
    /// </summary>
    /// <param name="viewportHeight">结果区可视高度；半页与整页都按它算。</param>
    /// <remarks>
    /// 跳到端点（<see cref="ResultScrollAction.ToStart"/>/<see cref="ResultScrollAction.ToEnd"/>）
    /// 返回 0：终点位置只有宿主自己知道（WebView 读 <c>scrollHeight</c>，Avalonia 读
    /// <c>Extent.Height</c>），这里给一个假数字反而会把调用方带偏。
    /// </remarks>
    public static (double Dx, double Dy) Measure(
        ResultScrollAction action,
        double viewportHeight)
    {
        // 可视高度异常时退成 0，由调用方 max(0) 兜底；这里不抛，滚动失败不该炸整个界面。
        var viewport = double.IsFinite(viewportHeight) ? Math.Max(viewportHeight, 0) : 0;
        var page = Math.Max(viewport - LineHeight, LineHeight);
        var half = Math.Max(viewport / 2, LineHeight);

        return action switch
        {
            ResultScrollAction.LineUp => (0, -LineHeight),
            ResultScrollAction.LineDown => (0, LineHeight),
            ResultScrollAction.Left => (-ColumnWidth, 0),
            ResultScrollAction.Right => (ColumnWidth, 0),
            ResultScrollAction.HalfPageUp => (0, -half),
            ResultScrollAction.HalfPageDown => (0, half),
            ResultScrollAction.PageUp => (0, -page),
            ResultScrollAction.PageDown => (0, page),
            _ => (0, 0),
        };
    }

    /// <summary>是否是「跳到端点」类动作；<paramref name="toEnd"/> 区分末尾与开头。</summary>
    public static bool IsJump(ResultScrollAction action, out bool toEnd)
    {
        toEnd = action == ResultScrollAction.ToEnd;
        return action is ResultScrollAction.ToStart or ResultScrollAction.ToEnd;
    }

    /// <summary>
    /// 把一条动作作用在当前偏移上，返回新的偏移（已夹进可滚范围）。
    /// </summary>
    /// <param name="scrollableHeight">可滚高度（内容高 - 视口高）；小于 0 按 0 处理。</param>
    /// <remarks>
    /// 夹取放内核而不是让宿主自己做：<c>ScrollViewer</c> 会自己夹，但 WebView 的
    /// <c>scrollBy</c> 不会 —— 两端表现因此分叉（Arc 滚到头就停，WPF 端「滚过头」后
    /// 再往回滚手感不对）。这里先夹一次，两端拿到的就是同一个目标位置。
    /// </remarks>
    public static (double X, double Y) Apply(
        ResultScrollAction action,
        double offsetX,
        double offsetY,
        double viewportHeight,
        double scrollableWidth,
        double scrollableHeight)
    {
        var maxX = Math.Max(scrollableWidth, 0);
        var maxY = Math.Max(scrollableHeight, 0);

        if (IsJump(action, out var toEnd))
        {
            return (Math.Clamp(offsetX, 0, maxX), toEnd ? maxY : 0);
        }

        var (dx, dy) = Measure(action, viewportHeight);
        return (Math.Clamp(offsetX + dx, 0, maxX), Math.Clamp(offsetY + dy, 0, maxY));
    }

    /// <summary>给 WebView 的脚本（文档级滚动）。</summary>
    /// <remarks>
    /// 结果页是普通文档流（<c>html,body</c> 高度自适应、<c>.linqcode-results</c> 只负责内边距），
    /// 所以 <c>window.scrollTo/scrollBy</c> 直接生效，不需要找内部滚动容器。
    /// 只要有人把页面改成一个 <c>overflow:auto</c> 的定高容器，这段脚本就会静默失效
    /// （不报错、不滚动）—— <c>ResultScrollTests</c> 用「半页/整页必须问 <c>window.innerHeight</c>」
    /// 钉住这个前提。
    /// <para>
    /// 半页与整页由页面自己算：窗口高度不等于文档可视高度（页签条、内边距都要扣掉），
    /// 用窗口高度换算出来的「一页」会多滚几十像素。
    /// </para>
    /// </remarks>
    public static string BuildScript(ResultScrollAction action)
    {
        if (IsJump(action, out var toEnd))
        {
            return toEnd
                ? "window.scrollTo(0,document.documentElement.scrollHeight);"
                : "window.scrollTo(0,0);";
        }

        // 半页/整页由页面自己算：window.innerHeight 是文档可视高（已扣掉滚动条）。
        var expression = action switch
        {
            ResultScrollAction.HalfPageUp => "(window.innerHeight/2)*-1",
            ResultScrollAction.HalfPageDown => "(window.innerHeight/2)",
            ResultScrollAction.PageUp => "(Math.max(window.innerHeight-20,20))*-1",
            ResultScrollAction.PageDown => "(Math.max(window.innerHeight-20,20))",
            _ => null,
        };

        if (expression is not null)
        {
            return $"window.scrollBy(0,{expression});";
        }

        // 走到这里是按行/按列的动作：与视口无关，视口高度传 0 即可。
        var (dx, dy) = Measure(action, 0);
        return string.Create(CultureInfo.InvariantCulture, $"window.scrollBy({dx:0.##},{dy:0.##});");
    }

    /// <summary>滚到末尾的脚本（「自动滚动结果到末尾」每次刷新后调用）。</summary>
    public static string ScrollToEndScript => "window.scrollTo(0,document.documentElement.scrollHeight);";

    /// <summary>日志用的一行描述：两条命令行都会写进离屏验收日志，措辞要能对上。</summary>
    public static string Describe(ResultScrollAction action) => action switch
    {
        ResultScrollAction.LineUp => "line up",
        ResultScrollAction.LineDown => "line down",
        ResultScrollAction.Left => "left",
        ResultScrollAction.Right => "right",
        ResultScrollAction.HalfPageUp => "half page up",
        ResultScrollAction.HalfPageDown => "half page down",
        ResultScrollAction.PageUp => "page up",
        ResultScrollAction.PageDown => "page down",
        ResultScrollAction.ToStart => "to start",
        ResultScrollAction.ToEnd => "to end",
        _ => action.ToString(),
    };

    /// <summary>
    /// 在结果块的来源行号表里找「光标行对应的那一块」。
    /// </summary>
    /// <param name="sourceLines">按显示顺序排列的块来源行号；<c>null</c> 表示该块没有行号。</param>
    /// <param name="targetLine">编辑器光标所在行（1 起）。</param>
    /// <returns>块下标；<paramref name="sourceLines"/> 里一个行号都没有时返回 -1。</returns>
    /// <remarks>
    /// 取「行号 ≤ 光标行」的最后一个块：光标停在一段代码中间时，读者要的是这段代码<b>之前</b>
    /// 那一次输出的位置，而不是之后某个更靠下的块（滚过头还得自己往回找）。
    /// 光标在所有输出之前时退回第一块有行号的块；两个前端共用这一份判定，
    /// 否则「WPF 滚上、Arc 滚下」这种分歧永远只在肉眼验收时才发现。
    /// </remarks>
    public static int FindSourceIndex(IReadOnlyList<int?> sourceLines, int targetLine)
    {
        ArgumentNullException.ThrowIfNull(sourceLines);

        var best = -1;
        var first = -1;
        for (var i = 0; i < sourceLines.Count; i++)
        {
            if (sourceLines[i] is not { } line)
            {
                continue;
            }

            if (first < 0)
            {
                first = i;
            }

            // 行号按输出顺序递增；这里不假设有序，遇到更靠后的行号也算命中。
            if (line <= targetLine)
            {
                best = i;
            }
        }

        return best >= 0 ? best : first;
    }

    /// <summary>把动作按「有方向」还是「跳端点」分组：菜单里就是这么排的。</summary>
    public static IReadOnlyList<ResultScrollAction> MenuOrder { get; } =
    [
        ResultScrollAction.LineUp,
        ResultScrollAction.LineDown,
        ResultScrollAction.HalfPageUp,
        ResultScrollAction.HalfPageDown,
        ResultScrollAction.PageUp,
        ResultScrollAction.PageDown,
        ResultScrollAction.Left,
        ResultScrollAction.Right,
        ResultScrollAction.ToStart,
        ResultScrollAction.ToEnd,
    ];
}
