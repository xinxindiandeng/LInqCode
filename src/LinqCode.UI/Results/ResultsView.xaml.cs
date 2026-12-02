using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.UI.Debugging;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView : UserControl, LinqCode.Abstractions.Results.IControlCommandHost
{
    // WebView2 对 NavigateToString 的硬限制是 2 MB；留出余量后改用虚拟主机加载落盘页面。
    private const int NavigateToStringLimit = 1_500_000;
    private const int FallbackTextLimit = 500_000;

    private const double ChartWidth = 720;
    private const double ChartHeight = 280;
    private const string ResultsHostName = "linqcode-results.local";
    private static readonly TimeSpan LargeRenderInterval = TimeSpan.FromMilliseconds(750);

    private static readonly string ResultsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LinqCode",
        "Results");

    public static readonly DependencyProperty ChunksProperty = DependencyProperty.Register(
        nameof(Chunks),
        typeof(IEnumerable),
        typeof(ResultsView),
        new PropertyMetadata(null, OnChunksChanged));

    public static readonly DependencyProperty IsRunningProperty = DependencyProperty.Register(
        nameof(IsRunning),
        typeof(bool),
        typeof(ResultsView),
        new PropertyMetadata(false, OnStateChanged));

    /// <summary>
    /// 结果区嵌套折叠层级（-1 = 全部展开，0-4 = 折到第几层）。改动即重排，不重跑查询。
    /// </summary>
    public static readonly DependencyProperty NestingLevelProperty = DependencyProperty.Register(
        nameof(NestingLevel),
        typeof(int),
        typeof(ResultsView),
        new PropertyMetadata(ResultNesting.ShowAll, OnStateChanged));

    public static readonly DependencyProperty AiServicesProperty = DependencyProperty.Register(
        nameof(AiServices),
        typeof(AiPanelServices),
        typeof(ResultsView),
        new PropertyMetadata(null, OnAiServicesChanged));

    private readonly DispatcherTimer _renderTimer;
    private bool _webViewReady;
    private bool _webViewInitializing;
    private bool _webViewFailed;
    private bool _webViewEventsAttached;
    private bool _resultsHostMapped;
    private bool _collapsed;
    private string? _currentHtmlFile;
    private long _lastHtmlBytes;

    /// <summary>
    /// 每张图表当前的交互状态（隐藏了哪些系列、放大到几倍），下标就是 <c>data-chart</c>。
    /// </summary>
    /// <remarks>
    /// 每次重建 HTML 都重置：换了一批结果之后再保留「上次藏了哪条线」会把新数据的一条线无故藏起来。
    /// </remarks>
    private readonly List<ChartViewState> _chartStates = [];
    private DateTime _lastLargeRender;
    private bool _renderPending;

    /// <summary>增量渲染：上一次真正导航的整页文档由哪些块组成（按引用比）。</summary>
    /// <remarks>
    /// 流式输出时每 60ms 全量重建整页 HTML + 写盘 + 重新导航，大结果上是 O(n²)
    /// 的重复劳动。首屏渲染完之后，新增的块只要通过脚本追加进 DOM 就够；
    /// 这张表就是「页面上已经有什么」的账本。空数组表示还没有可追加的页面。
    /// </remarks>
    private IReadOnlyList<ResultChunk> _renderedChunks = Array.Empty<ResultChunk>();

    /// <summary>上一次导航是否真的落到了页面（false 时不能追加，必须重来一次整页）。</summary>
    private bool _renderedDocument;

    /// <summary>渲染时的主题与折叠层级：变了就得整页重建（追加无法改已有块）。</summary>
    private bool _renderedDark;
    private int _renderedNesting = ResultNesting.ShowAll;

    /// <summary>追加脚本执行中：期间的刷新只置 pending，避免两次追加交叉写 DOM。</summary>
    private bool _appendBusy;
    private bool _appendPending;

    private string _activeTab = "results";
    private QueryTabViewModel? _viewModel;
    private CancellationTokenSource? _inspectionCts;
    private ResultSetItem[] _resultSets = [];
    private readonly ResultSetRowCache _rowCache = new();

    /// <summary>按结果块缓存的「折叠后 HTML」：折叠要解析整块 XML，不能每次重建都重做。</summary>
    /// <remarks>
    /// 键必须按<b>引用</b>比：<see cref="ResultChunk"/> 是 record，默认相等性会把 Html 整串算进哈希，
    /// 每查一次就哈希一遍几百 KB 的字符串，比重新折叠还贵。
    /// <para>
    /// 流式期间（60ms 一次重建）没有这张表就是「每 60ms 把所有 Html 块重新 XDocument.Parse 一遍」，
    /// 块越多越卡；有了它，每块只在到货时折一次。换层级时整表重建，换文档时清空。
    /// </para>
    /// </remarks>
    private readonly Dictionary<ResultChunk, string> _nestingCache = new(ReferenceEqualityComparer.Instance);
    private int _nestingCacheLevel = ResultNesting.ShowAll;

    // 各页签控件按需创建：没用到的页签不占启动时间和内存。
    private SyntaxTextView? _expressionView;
    private SqlTextView? _sqlView;
    private InspectionPanel? _inspectionPanel;
    private SyntaxTreeTableView? _syntaxTable;
    private DebugPanel? _debugPanel;
    private AiChatPanel? _aiPanel;
    private string _expressionText = string.Empty;
    private string _sqlText = string.Empty;

    public ResultsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;

        // 结果块是流式到达的：合并成每 ~60ms 一次刷新，避免逐块重建整页 HTML（O(n²)）。
        _renderTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(60),
        };
        _renderTimer.Tick += OnRenderTimerTick;
    }

}
