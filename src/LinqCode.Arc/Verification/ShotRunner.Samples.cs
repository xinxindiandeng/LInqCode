using Avalonia.Headless;
using LinqCode.Core.Charts;
using LinqCode.Arc.Services.Results;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{
    /// <summary>
    /// 控件块标签：六种控件同屏，验证 Arc 用原生控件还原脚本 Dump 出来的交互元素。
    /// </summary>
    /// <remarks>
    /// 这一段与 WPF 版 HTML 结果区渲染的是同一份功能层产物（<c>data-lp-ctl</c>）。
    /// 末尾必须 <c>Util.StopRunning</c>：控件有处理器时脚本会等用户交互（与 WPF 版一致，
    /// 本轮给 Arc 接上反向通道后才真正生效），离屏验收没人点，不主动收线就会一直挂着。
    /// </remarks>
    private const string ControlsCode = """
        var txt = new TextBox("姓名");
        txt.TextInput += (_, e) => ("输入：" + txt.Text).Dump();

        var btn = new Button("打招呼", _ => { ("点了：" + txt.Text).Dump(); });
        var chk = new CheckBox("记住我");
        var sel = new SelectBox(new[] { "甲", "乙" });
        sel.SelectionChanged += (_, _) => ("选中：" + sel.SelectedIndex).Dump();
        var rng = new RangeControl(0, 10);
        var color = new Hyperlink("文档", "https://example.com");
        var multi = new SelectBox(SelectBoxKind.MultiSelectListBox, new[] { "红", "绿", "蓝" });
        multi.SelectedIndexes = new[] { 0, 2 };

        new Div(new Control[] { txt, btn, chk, sel, rng, color, multi }).Dump("交互控件");

        Util.StopRunning();
        """;


    /// <summary>
    /// 长文本输出：验结果滚动命令族（页 / 首尾）真的滚了。
    /// </summary>
    /// <remarks>
    /// 不能只断言「菜单项存在」：滚动的失败方式是没有异常、没有日志，只是屏幕不动。
    /// 160 行在 300px 高的结果区里必定溢出，<c>Offset.Y</c> 才有可测的变化。
    /// </remarks>
    private const string ScrollCode = """
        for (var i = 1; i <= 160; i++)
        {
            Console.WriteLine($"row {i:D3} ——— 结果滚动的长文本样本 ———");
        }
        """;


    /// <summary>
    /// 嵌套折叠标签：订单 → 客户 → 地址，正好三层。
    /// </summary>
    /// <remarks>
    /// 折到 0 层时「客户」那一格应该变成 <c>客户 {3}</c>；不折时它是一整行压平的文字。
    /// 两种形态在截图上的差别就是「这一格是不是还在倒垃圾」，所以这个标签要专门拍两张。
    /// </remarks>
    private const string NestedCode = """
        var orders = new[]
        {
            new
            {
                序号 = 1,
                客户 = new { 姓名 = "张三", 城市 = "成都", 地址 = new { 街道 = "天府大道", 门牌 = 18 } },
                金额 = 2180m,
            },
            new
            {
                序号 = 2,
                客户 = new { 姓名 = "李四", 城市 = "杭州", 地址 = new { 街道 = "文一西路", 门牌 = 9 } },
                金额 = 1520m,
            },
        };

        orders.Dump("订单（含客户与地址）");
        """;


    /// <summary>
    /// 图表标签：一张柱状 + 一张折线 + 一张饼，三张图都在同一块结果区里，
    /// 一张截图就能看出「三种图形都画出来了，且块列表排版没崩」。
    /// </summary>
    private const string ChartCode = """
        var orders = new[]
        {
            new { City = "成都", Month = "一月", Amount = 2180.0 },
            new { City = "杭州", Month = "一月", Amount = 1280.0 },
            new { City = "上海", Month = "一月", Amount = 640.0 },
            new { City = "成都", Month = "二月", Amount = 1520.0 },
            new { City = "杭州", Month = "二月", Amount = 1980.0 },
            new { City = "上海", Month = "二月", Amount = 860.0 },
        };

        orders.Chart(o => o.City, o => o.Amount, "城市金额（柱状）", ChartKind.Bar);
        orders.Chart(o => o.Month, o => o.Amount, o => o.City, "按月趋势（折线）");
        orders.Chart(o => o.City, o => o.Amount, "城市占比（饼图）", ChartKind.Pie);
        """;


    /// <summary>
    /// 饼图标签：单独一张，因为三块图叠起来超过一屏，饼图会被裁在视口外。
    /// 结果区调高到 420 正好一屏放下一张饼。
    /// </summary>
    private const string PieCode = """
        var share = new[]
        {
            new { City = "成都", Amount = 3700.0 },
            new { City = "杭州", Amount = 3260.0 },
            new { City = "上海", Amount = 1500.0 },
        };

        share.Chart(s => s.City, s => s.Amount, "城市占比（饼图）", ChartKind.Pie);
        """;


    /// <summary>
    /// 面积 / 散点：两种图形各一张，用来验「新图形进了同一套布局」。
    /// 悬浮提示要靠指针，headless 下没有真指针，改由控件内部的 <c>HoverAt</c> 走同一条路径。
    /// </summary>
    private const string ChartKindsCode = """
        var traffic = new[]
        {
            new { Day = "周一", Visits = 320.0 },
            new { Day = "周二", Visits = 480.0 },
            new { Day = "周三", Visits = 410.0 },
            new { Day = "周四", Visits = 690.0 },
            new { Day = "周五", Visits = 820.0 },
        };

        traffic.Chart(t => t.Day, t => t.Visits, "日访问量（面积）", ChartKind.Area);

        var samples = new[]
        {
            new { Hour = "08:00", Latency = 42.0 },
            new { Hour = "10:00", Latency = 58.0 },
            new { Hour = "12:00", Latency = 130.0 },
            new { Hour = "14:00", Latency = 61.0 },
            new { Hour = "16:00", Latency = 47.0 },
        };

        samples.Chart(s => s.Hour, s => s.Latency, "接口延迟（散点）", ChartKind.Scatter);
        """;


    /// <summary>
    /// 雷达 / 漏斗：第七、第八种图形。雷达只喂「多维评分」——拿时间序列画雷达，
    /// 首尾会接在一起，看起来像「循环」。漏斗给五个转化阶段，段内写「阶段 + 人数」。
    /// </summary>
    private const string RadarFunnelCode = """
        var scores = new[]
        {
            new { Metric = "可读性", Team = "后端", Score = 82.0 },
            new { Metric = "性能", Team = "后端", Score = 68.0 },
            new { Metric = "测试", Team = "后端", Score = 74.0 },
            new { Metric = "文档", Team = "后端", Score = 55.0 },
            new { Metric = "复用", Team = "后端", Score = 63.0 },
            new { Metric = "可读性", Team = "前端", Score = 76.0 },
            new { Metric = "性能", Team = "前端", Score = 58.0 },
            new { Metric = "测试", Team = "前端", Score = 81.0 },
            new { Metric = "文档", Team = "前端", Score = 64.0 },
            new { Metric = "复用", Team = "前端", Score = 72.0 },
        };

        scores.Chart(s => s.Metric, s => s.Score, s => s.Team, "团队评分（雷达）", ChartKind.Radar);

        var funnel = new[]
        {
            new { Step = "曝光", Users = 12000.0 },
            new { Step = "点击", Users = 6400.0 },
            new { Step = "加购", Users = 2600.0 },
            new { Step = "下单", Users = 1150.0 },
            new { Step = "支付", Users = 860.0 },
        };

        funnel.Chart(f => f.Step, f => f.Users, "转化漏斗（漏斗）", ChartKind.Funnel);
        """;


    /// <summary>
    /// 双轴：收入（万元）与毛利率（比例）量纲差四个数量级。共用一根轴时毛利率会被压成贴着底边的一条直线，
    /// 这张图就是用来验「右轴自成一套刻度」的。
    /// </summary>
    private const string DualAxisCode = """
        var finance = new[]
        {
            new { Month = "一月", Revenue = 2180.0, Margin = 0.35 },
            new { Month = "二月", Revenue = 2640.0, Margin = 0.30 },
            new { Month = "三月", Revenue = 2310.0, Margin = 0.26 },
            new { Month = "四月", Revenue = 3120.0, Margin = 0.28 },
            new { Month = "五月", Revenue = 3480.0, Margin = 0.22 },
        };

        finance.ChartSecondary(
            f => f.Month,
            f => f.Revenue,
            f => f.Margin,
            rightName: "毛利率",
            leftName: "收入",
            title: "收入与毛利率（双轴）");
        """;


    /// <summary>纯表格查询：用来截「原生表格」那条路（列宽拖动、表头、分页条都在图上）。</summary>
    private const string GridOnlyCode = """
        var rows = Enumerable.Range(1, 40)
            .Select(index => new
            {
                序号 = index,
                城市 = index % 3 == 0 ? "杭州" : index % 3 == 1 ? "上海" : "成都",
                金额 = index * 137,
                名称 = $"行 {index}",
            })
            .ToArray();

        rows.Dump("订单明细");
        """;


    /// <summary>
    /// 调试截图样例。Console.Out 被执行引擎重定向进结果面板（LINQPad 语义），
    /// 只有 stderr 才会经 netcoredbg 以 output 事件到达调试页输出区——
    /// 其中一条故意带上「错误」字样，验收错误行染色。
    /// </summary>
    private const string DebugShotCode = """
        // 调试样例：stderr 输出会进调试页的适配器输出（Console.Out 进结果面板）。
        Console.Error.WriteLine("调试输出：程序已启动");
        var sum = 0;
        for (var i = 1; i <= 3; i++)
        {
            sum += i;
            Console.Error.WriteLine($"调试输出：i={i}, sum={sum}");
        }

        Console.Error.WriteLine("模拟错误：这行演示输出区把错误行染红");
        Console.Error.WriteLine("调试输出：结束 sum=" + sum);
        """;


    private const string ExceptionShotCode = """
        var divisor = 0;
        var boom = 6 / divisor;
        Console.Error.WriteLine("这行不会执行到：" + boom);
        """;
}
