using System.IO;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services;
using LinqCode.Core.Charts;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Services.Output;
using LinqCode.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.Arc.Verification;

/// <summary>
/// 离屏渲染：把真实窗口按两种外观各截一张，作为界面验收证据。
/// </summary>
/// <remarks>
/// 与 WPF 版的做法一致（离屏渲染 + 目检），但省掉了「抢焦点、被遮挡」那类问题：
/// Avalonia 的 headless 平台不需要真实窗口，跑在 CI 里也能出图。
/// 渲染前必须跑一遍查询：没有结果的窗口只能验收排版，验收不了「功能接通」。
/// </remarks>
internal static partial class ShotRunner
{
    /// <summary>
    /// 跑一整轮界面验收：先把数据跑出来，再起 headless 窗口逐页截图。
    /// </summary>
    /// <remarks>
    /// 这里只做编排。每一步都落在 <see cref="ShotSession"/> 上，步骤之间共享的状态也在那里——
    /// 拆之前它们是这个方法的局部变量，语句、断言与顺序都没改，只是搬了位置。
    /// </remarks>
    public static int Run(string[] args)
    {
        var directory = ArgumentValue(args, "--out-dir")
            ?? Path.Combine(Environment.CurrentDirectory, "artifacts", "shots");
        Directory.CreateDirectory(directory);

        // 验收自己的数据根：连接仓库、示例库、设置全落在临时目录，跑完连目录一起删。
        // 不隔离的话，每次 --shot 都会往真实 %APPDATA%\LinqCode\arc\connections.json 里追加一个
        // lp-arc-shot-<guid> 连接，而它指向的库在结束时被删掉——用户看到的就是一堆打不开的空库。
        var dataRoot = Path.Combine(Path.GetTempPath(), $"lp-arc-shot-data-{Guid.NewGuid():N}");

        // WinExe 没有控制台，崩溃信息会消失；整个过程写一份阶段日志，出问题时能看到停在哪一步。
        var log = new StringBuilder();
        void Note(string message)
        {
            log.AppendLine($"{DateTime.Now:HH:mm:ss.fff} {message}");
            File.WriteAllText(Path.Combine(directory, "arc-shot.log"), log.ToString(), new UTF8Encoding(false));
        }

        try
        {
            Note("start");
            ArcLocalizationHub.Current = Localizer.Create();

            // 顺序很关键：Avalonia 装好之后当前线程就带上了同步上下文，
            // 此时再 GetAwaiter().GetResult() 等异步查询，续体会排队回到这个线程，而线程正被自己堵着 —— 死锁。
            // 所以先把数据跑出来（PrepareData），再启动渲染（SetupWindow）。
            var session = new ShotSession(directory, Note);
            var provider = CreateProvider(session, dataRoot);
            using var providerScope = new AsyncDisposeScope(provider);

            session.PrepareServices(provider);
            session.PrepareDocuments();
            session.SetupWindow();
            session.CaptureShellPages();
            session.CaptureOutputTabs();
            session.CaptureNesting();
            session.CaptureControls();
            session.CaptureCharts();
            session.CaptureChartDrillDown();
            session.CaptureChartKinds();
            session.CaptureChartPolarAndDual();
            session.ExportCharts();
            session.CaptureScroll();
            session.CaptureInspectionAndSyntax();
            session.CaptureDebugStart();
            session.CaptureDebugRunToCursor();
            session.CaptureDebugWatch();
            session.CaptureDebugException();
            session.CaptureDebugSetNextStatement();
            session.CaptureDebugOutputReceipt();
            session.CaptureSettingsAndReferences();
            session.CaptureConnectionsAndAi();
            session.CaptureHelpAndFeedback();
            session.CaptureHeaderRoundTrip();

            Note("done");
            return 0;
        }
        catch (Exception ex)
        {
            log.AppendLine(ex.ToString());
            File.WriteAllText(Path.Combine(directory, "arc-shot.log"), log.ToString(), new UTF8Encoding(false));
            return 1;
        }
        finally
        {
            TryDeleteDirectory(dataRoot);
        }
    }

    /// <summary>
    /// 组合根。Post 回调要等窗口起来之后才切到 Dispatcher，否则第一发查询就死锁。
    /// </summary>
    /// <remarks>
    /// 未 Setup 时 Dispatcher 还没有可用的队列，CheckAccess/Post 的行为都不可靠——
    /// 所以用 <see cref="ShotSession.UiReady"/> 做闸门：窗口启动前的回写一律在本线程直接执行，
    /// 不然第一发查询永远等不到回写（实测卡死在 running query 1）。
    /// </remarks>
    private static ServiceProvider CreateProvider(ShotSession session, string dataRoot) =>
        ArcComposition.Create(new ArcStartupOptions
        {
            // 调试会话的 DAP 事件来自 I/O 线程：必须切回界面线程再改绑定集合，
            // 否则 DataGrid/ListBox 会以 VerifyAccess 拒绝（截图里表现为「启动失败」）。
            Post = action =>
            {
                if (!session.UiReady || Dispatcher.UIThread.CheckAccess())
                {
                    action();
                }
                else
                {
                    Dispatcher.UIThread.Post(action);
                }
            },
            PluginsEnabled = false,
            // 截图里的临时库与连接只活在这一轮，绝不进用户的连接仓库。
            DataRoot = dataRoot,
        });


    private static string? ArgumentValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }


    /// <summary>
    /// 删整棵验收数据目录。删不掉就留着：里面有 SQLite 与日志句柄时，
    /// 让系统临时目录自己回收，比在验收末尾抛异常更合适。
    /// </summary>
    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
