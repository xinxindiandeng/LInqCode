using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

/// <summary>
/// 主窗口：只负责窗口外壳（自绘标题栏、窗口按钮、主题切换、标签点击）与菜单接线。
/// </summary>
/// <remarks>
/// 这里是界面与系统打交道的唯一一处，全部用 Avalonia 的跨平台 API：
/// <list type="bullet">
/// <item>拖动窗口用 <c>BeginMoveDrag</c>，不碰 Win32 的 <c>SendMessage(WM_NCLBUTTONDOWN)</c>；</item>
/// <item>标题栏用 <c>ExtendClientArea*</c>，Windows / macOS / Linux 各自交给平台处理装饰与缩放；</item>
/// <item>没有 <c>System.Windows.*</c>、没有 <c>DllImport</c>、没有注册表。</item>
/// </list>
/// </remarks>
public partial class MainWindow : Window
{
    private ShellViewModel? _shell;
    private bool _closeConfirmed;
    private ResultsFloatingWindow? _floatingResults;

    public MainWindow()
    {
        InitializeComponent();

        DataContextChanged += OnDataContextChanged;
        PropertyChanged += OnWindowPropertyChanged;
        Closing += OnClosing;
        Closed += (_, _) => DisposeTrayIcons();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);

        // 图表下钻：图表控件在 DataTemplate 里批量生成，只能在窗口这一层接冒泡事件。
        AddHandler(Controls.ChartView.PointActivatedEvent, OnChartPointActivated);
        InitializeTrayIcon();
    }

    // ------------------------------------------------------------------ 托盘

    /// <summary>
    /// 托盘：常驻图标（点一下恢复窗口），右键菜单提供「显示窗口 / 退出」。
    /// 最小化即藏进托盘（见 <see cref="OnWindowPropertyChanged"/>）。
    /// 图标与标题栏的应用标识同款：圆角块 + “lp”，运行时画成位图，不引入新的资源文件。
    /// TrayIcon 只能挂在 Application 上（Avalonia 的附加属性定义如此）。
    /// </summary>
    private void InitializeTrayIcon()
    {
        var trayIcon = new TrayIcon
        {
            ToolTipText = ArcLocalizationHub.Current?["App.Title"] ?? "LinqPad Demo",
            Icon = MakeTrayIcon(),
            IsVisible = true,
        };
        trayIcon.Clicked += (_, _) => RestoreFromTray();

        var menu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem(ArcLocalizationHub.Current?["Tray.Show"] ?? "显示窗口")
        {
            // 点击恢复窗口；用 ViewModel 无关的本地委托，托盘不依赖具体服务。
            Command = new RelayCommand(RestoreFromTray),
        });
        menu.Items.Add(new NativeMenuItem(ArcLocalizationHub.Current?["Tray.Exit"] ?? "退出")
        {
            Command = new RelayCommand(Close),
        });
        trayIcon.Menu = menu;

        if (Application.Current is { } app)
        {
            TrayIcon.SetIcons(app, new TrayIcons { trayIcon });
        }
    }

    private void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    /// <summary>窗口关闭后清掉托盘图标，避免常驻残留。</summary>
    private void DisposeTrayIcons()
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        var icons = TrayIcon.GetIcons(app);
        if (icons is null)
        {
            return;
        }

        foreach (var icon in icons)
        {
            icon.Dispose();
        }

        TrayIcon.SetIcons(app, null);
    }

    /// <summary>把标题栏那枚「圆角块 + lp」矢量标识画成 32×32 位图给托盘用。</summary>
    private static WindowIcon MakeTrayIcon()
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(32, 32), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        {
            var background = new SolidColorBrush(Color.Parse("#20242E"));
            var foreground = new SolidColorBrush(Color.Parse("#F2F4F8"));
            context.FillRectangle(background, new Rect(1, 1, 30, 30), cornerRadius: 7);

            var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
            var text = new FormattedText(
                "lp",
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface,
                15,
                foreground);
            // 文本居中：以基线为锚手动对齐（FormattedText 上半高的经验值）。
            context.DrawText(
                text,
                new Point((32 - text.Width) / 2, (32 - text.Height) / 2 + text.Height * 0.05));
        }

        return new WindowIcon(bitmap);
    }

}
