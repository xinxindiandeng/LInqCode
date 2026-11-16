using System.Diagnostics;
using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Lp.Abstractions.Database;
using Lp.Arc.Dialogs;
using Lp.Arc.Localization;
using Lp.Arc.Services;
using Lp.Arc.Services.Ai;
using Lp.Arc.Services.Connections;
using Lp.Arc.Services.Documents;
using Lp.Arc.Services.Explorer;
using Lp.Arc.Services.Instructions;
using Lp.Arc.Services.Output;
using Lp.Arc.Services.Plugins;
using Lp.Arc.Services.Settings;
using Lp.Arc.Shell;
using Lp.Localization;
using Microsoft.Extensions.DependencyInjection;
using TKCode.Arc;

namespace Lp.Arc.Verification;

/// <summary>
/// 离屏渲染：把真实窗口按两种外观各截一张，作为界面验收证据。
/// </summary>
/// <remarks>
/// 与 WPF 版的做法一致（离屏渲染 + 目检），但省掉了「抢焦点、被遮挡」那类问题：
/// Avalonia 的 headless 平台不需要真实窗口，跑在 CI 里也能出图。
/// 渲染前必须跑一遍查询：没有结果的窗口只能验收排版，验收不了「功能接通」。
/// </remarks>
internal static class ShotRunner
{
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

    public static int Run(string[] args)
    {
        var directory = ArgumentValue(args, "--out-dir")
            ?? Path.Combine(Environment.CurrentDirectory, "artifacts", "shots");
        Directory.CreateDirectory(directory);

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
            // 所以先把数据跑出来，再启动渲染。
            var provider = ArcComposition.Create(new ArcStartupOptions
            {
                // 调试会话的 DAP 事件来自 I/O 线程：必须切回界面线程再改绑定集合，
                // 否则 DataGrid/ListBox 会以 VerifyAccess 拒绝（截图里表现为「启动失败」）。
                Post = action =>
                {
                    if (Dispatcher.UIThread.CheckAccess())
                    {
                        action();
                    }
                    else
                    {
                        Dispatcher.UIThread.Post(action);
                    }
                },
                PluginsEnabled = false,
            });
            using var providerScope = new AsyncDisposeScope(provider);

            var documents = provider.GetRequiredService<ArcDocumentHost>();
            var plugins = provider.GetRequiredService<ArcPluginService>();
            var explorer = provider.GetRequiredService<ArcExplorerService>();
            var connections = provider.GetRequiredService<ArcConnectionService>();
            var schema = provider.GetRequiredService<ArcSchemaService>();
            var ai = provider.GetRequiredService<ArcAiAssistantService>();
            var instructions = provider.GetRequiredService<ArcInstructionService>();
            var shell = new ShellViewModel(
                documents,
                plugins,
                explorer,
                preferences: null,
                connections,
                schema,
                ai,
                instructions,
                provider.GetRequiredService<ITableDataService>());

            // 数据库对话框要有真数据可看：临时建一个库、一张表、两行，截图里才能验收列与数据。
            var tableData = provider.GetRequiredService<ITableDataService>();
            var shotDatabasePath = Path.Combine(Path.GetTempPath(), $"lp-arc-shot-{Guid.NewGuid():N}.db");
            var shotConnection = Task.Run(() => connections.CreateDatabaseAsync(shotDatabasePath))
                .GetAwaiter().GetResult();
            var shotConnectionString = Task.Run(() => connections.ResolveConnectionStringAsync(shotConnection))
                .GetAwaiter().GetResult();
            Task.Run(async () =>
            {
                await tableData.CreateTableAsync(shotConnectionString, new TableSchemaInfo("Contacts",
                [
                    new TableColumnInfo("Id", "INTEGER", IsNullable: false, IsPrimaryKey: true, IsAutoIncrement: true),
                    new TableColumnInfo("Name", "TEXT"),
                    new TableColumnInfo("City", "TEXT"),
                ]));
                await tableData.InsertRowAsync(shotConnectionString, "Contacts", [null, "Alice", "Hangzhou"]);
                await tableData.InsertRowAsync(shotConnectionString, "Contacts", [null, "Bob", "Shanghai"]);
            }).GetAwaiter().GetResult();
            Note($"shot database ready: {shotDatabasePath}");

            // 造三个标签：第一个跑出真实结果（截图里要看得见表格），
            // 第二个故意跑 SQL（标签上会出现红点，验证状态点确实按文档区分），第三个留空。
            var first = documents.SelectedDocument
                ?? throw new InvalidOperationException("文档宿主开局应该自带一个文档。");
            Task.Run(() => first.RunAsync()).GetAwaiter().GetResult();
            Note($"query 1 done: {first.Results.Count} items, {first.StatusText}");

            var second = documents.NewDocument("SELECT * FROM Orders");
            Task.Run(() => second.RunAsync()).GetAwaiter().GetResult();
            Note($"query 2 done: {second.Results.Count} items, {second.StatusText}");

            // 纯表格标签：结果全是表格 → 走原生 DataGrid（混合输出走的是块列表，两条路都要有图）。
            var gridOnly = documents.NewDocument(GridOnlyCode);
            Task.Run(() => gridOnly.RunAsync()).GetAwaiter().GetResult();
            Note($"query 3 done: {gridOnly.Results.Count} items, {gridOnly.StatusText}, gridOnly={gridOnly.Output.IsGridOnly}");

            // 表达式标签：表达式树页签只有这种查询才有内容。
            var expression = documents.NewDocument("Enumerable.Range(1, 5).Sum()");
            expression.Language = "C# Expression";
            Task.Run(() => expression.RunAsync()).GetAwaiter().GetResult();
            Note($"query 4 done: {expression.Results.Count} items, {expression.StatusText}");

            documents.NewDocument();
            documents.Select(first);

            // 资源管理器列一次脚本目录（截图里能看出「我的脚本 / 示例」两页签与空态提示）。
            explorer.Reload();
            shell.IsSamples = false;
            Note($"tabs ready: {documents.Documents.Count}, selected={documents.SelectedDocument?.Title}");

            AppBuilder.Configure<App>()
                      .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                      // headless 只提供窗口与输入，真正把像素画出来还是要靠 Skia。
                      .UseSkia()
                      .UseArcApp()
                      .SetupWithoutStarting();
            Note("avalonia ready");

            var window = new MainWindow { DataContext = shell };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Note("window shown");

            Capture(window, shell, Path.Combine(directory, "arc-ui-light.png"), dark: false, Note);
            Capture(window, shell, Path.Combine(directory, "arc-ui-dark.png"), dark: true, Note);

            // 两张图只能证明「排版对」，「点标签能不能切」证明不了。
            // 这里用 headless 的输入注入点一下第二个标签：它走的是真实的路由与事件冒泡，
            // 正好覆盖 MainWindow 里那段「从 e.Source 往上找文档」的 code-behind。
            ClickTab(window, shell, documents.Documents[1], 1, Note);
            Capture(window, shell, Path.Combine(directory, "arc-ui-tab2.png"), dark: false, Note);

            // 再点回第一个标签：面板是常驻实例，切回来应该跟切走前一模一样。
            // 这张图与 arc-ui-light.png 做像素比对，就是「编辑器状态没被换掉」的证据。
            ClickTab(window, shell, first, 0, Note);
            Capture(window, shell, Path.Combine(directory, "arc-ui-back.png"), dark: false, Note);

            // 示例页：与 WPF 共用 samples 目录，按目录树呈现；顺便打开第一个文件，
            // 证明双击节点确实能落到标签上（语言识别也在这一步顺带记进日志）。
            shell.IsSamples = true;
            Dispatcher.UIThread.RunJobs();
            var firstSample = FirstSampleFile(explorer.SampleNodes);
            Note($"samples: roots={explorer.SampleNodes.Count}, files={explorer.Samples.Count}, first={firstSample?.Name}");
            Capture(window, shell, Path.Combine(directory, "arc-samples.png"), dark: false, Note);
            if (firstSample is not null)
            {
                var opened = shell.OpenSample(firstSample);
                Note($"sample opened: {opened?.Title}, language={opened?.Language}");
                documents.Select(first);
            }

            shell.IsSamples = false;
            Dispatcher.UIThread.RunJobs();

            // ===== 输出面板各页签 =====
            // 表格页：纯表格结果才走 DataGrid，所以单独挑那个标签。
            ClickTab(window, shell, gridOnly, 2, Note);
            SelectOutputTab(gridOnly, OutputTab.Results, Note);
            Capture(window, shell, Path.Combine(directory, "arc-out-grid.png"), dark: false, Note);
            var (columns, rows) = window.SelectedOutputGrid();
            Note($"grid: columns={columns}, rows={rows}");
            if (columns == 0 || rows == 0)
            {
                throw new InvalidOperationException($"结果表格没有建出列或行（columns={columns}, rows={rows}）。");
            }

            ClickTab(window, shell, expression, 3, Note);
            SelectOutputTab(expression, OutputTab.Expression, Note);
            Capture(window, shell, Path.Combine(directory, "arc-out-expression.png"), dark: false, Note);

            ClickTab(window, shell, second, 1, Note);
            SelectOutputTab(second, OutputTab.Sql, Note);
            Capture(window, shell, Path.Combine(directory, "arc-out-sql.png"), dark: false, Note);

            ClickTab(window, shell, first, 0, Note);
            SelectOutputTab(first, OutputTab.Inspection, Note);

            // 选中 C# 栏第一条代码行：一张图里同时能看到三栏同步高亮与标题行底色。
            var inspection = first.Output.Inspection;
            var firstCodeIndex = 0;
            while (firstCodeIndex < inspection.CSharpLines.Count
                && !inspection.CSharpLines[firstCodeIndex].IsCode)
            {
                firstCodeIndex++;
            }

            if (firstCodeIndex < inspection.CSharpLines.Count)
            {
                inspection.SelectCSharp(firstCodeIndex);
            }

            Capture(window, shell, Path.Combine(directory, "arc-out-inspection.png"), dark: false, Note);

            SelectOutputTab(first, OutputTab.Syntax, Note);

            // 选中一行再拍：表格高亮、属性栏、路径栏、图上那个粗边框是同一份状态，
            // 一张图就能看出四方联动有没有断。
            var syntax = first.Output.Syntax;
            if (syntax.Rows.Count > 1)
            {
                syntax.SelectRow(syntax.Rows[1].Index);
            }

            Capture(window, shell, Path.Combine(directory, "arc-out-syntax.png"), dark: false, Note);
            Note($"syntax: boxes={window.SelectedSyntaxGraphBoxes()}, nodes={syntax.GraphNodes.Count}"
                + $", rows={syntax.Rows.Count}, hint={syntax.Hint}"
                + $", properties={syntax.Detail.Properties.Count}, path={syntax.Detail.Path.Count}");

            // 关系图特写：391 行全展开时整棵树宽到 25% 也放不下，只看得到一片碎方框。
            // 折叠到顶层 + 切单栏，把图本身拍清楚。
            syntax.CollapseAll();
            window.ShowSyntaxGraphOnly();
            if (syntax.Rows.Count > 1)
            {
                syntax.SelectRow(syntax.Rows[1].Index);
            }

            PumpFrames();
            Capture(window, shell, Path.Combine(directory, "arc-out-graph.png"), dark: false, Note);
            Note($"graph: boxes={window.SelectedSyntaxGraphBoxes()}, zoom={window.SelectedSyntaxGraphZoom():P0}"
                + $", properties={syntax.Detail.Properties.Count}, path={syntax.Detail.Path.Count}");

            // 关系图是自绘的，配色走主题字典：深色下必须自己验一遍（白底黑字在这里最容易露馅）。
            Capture(window, shell, Path.Combine(directory, "arc-out-graph-dark.png"), dark: true, Note);

            // 调试页：真的走一遍「编译 → 找适配器 → 启动失败/暂停」，
            // 无 netcoredbg 的机器上这里会留下可操作的错误，而不是把窗口带崩。
            ClickTab(window, shell, first, 0, Note);
            first.ToggleBreakpoint(2);
            RunPumped(first.StartDebugAsync);
            WaitForDebugPause(first);
            Note($"debug start: status={first.StatusText}, state={first.Debug.StateText}, "
                + $"breakpoints={first.Debug.Breakpoints.Count}, verified={first.VerifiedBreakpoints.Count}, "
                + $"frames={first.Debug.Frames.Count}, locals={first.Debug.Locals.Count}, hasError={first.HasError}");
            SelectOutputTab(first, OutputTab.Debug, Note);
            Capture(window, shell, Path.Combine(directory, "arc-out-debug.png"), dark: false, Note);

            // 停住后单步一次：调用栈与局部变量只有暂停时才可能非空，截图里要看到它们。
            if (first.Debug.IsPaused)
            {
                first.Debug.StepOverCommand.Execute(null);
                PumpDebug(1000);
                WaitForDebugPause(first);
                Note($"debug step: state={first.Debug.StateText}, line={first.Debug.ExecutionLine}, "
                    + $"frames={first.Debug.Frames.Count}, locals={first.Debug.Locals.Count}");
                Capture(window, shell, Path.Combine(directory, "arc-out-debug-step.png"), dark: false, Note);
            }

            if (first.Debug.IsActive)
            {
                RunPumped(first.StopDebugAsync);
            }

            first.ToggleBreakpoint(2);

            // 选项对话框：XAML 能编译不代表运行时资源取得到，真开一次并截一张。
            CaptureOptionsDialog(Path.Combine(directory, "arc-options.png"), Note);

            // ===== 新功能：连接树、AI 页、指令助手、AI 设置 =====
            ClickTab(window, shell, first, 0, Note);
            if (schema.Roots.FirstOrDefault() is { } root)
            {
                root.IsExpanded = true;
                WaitForSchemaChildren(root);
                if (root.Children.FirstOrDefault() is { } database)
                {
                    database.IsExpanded = true;
                    WaitForSchemaChildren(database);
                }
            }

            Note($"schema: roots={schema.Roots.Count}, "
                + $"firstChildren={schema.Roots.FirstOrDefault()?.Children.Count}, "
                + $"grandChildren={schema.Roots.FirstOrDefault()?.Children.FirstOrDefault()?.Children.Count}, "
                + $"sample={connections.FindByName(ArcConnectionService.SampleConnectionName)?.Description}");
            Capture(window, shell, Path.Combine(directory, "arc-connections.png"), dark: false, Note);

            shell.ShowAiPanel();
            PumpFrames();
            Capture(window, shell, Path.Combine(directory, "arc-out-ai.png"), dark: false, Note);

            CaptureWindow(
                new InstructionAssistantWindow(instructions),
                Path.Combine(directory, "arc-instruction.png"),
                Note);
            CaptureWindow(
                new AiSettingsDialog(ai),
                Path.Combine(directory, "arc-ai-settings.png"),
                Note);

            // ===== 数据库工具对话框 =====
            CaptureWindow(
                new CreateTableWindow(tableData, shotConnectionString),
                Path.Combine(directory, "arc-db-create-table.png"),
                Note);
            CaptureWindow(
                new TableDataWindow(tableData, shotConnectionString, "Contacts"),
                Path.Combine(directory, "arc-db-table-data.png"),
                Note);
            var shotRows = Task.Run(() => tableData.LoadRowsAsync(shotConnectionString, "Contacts", 0, 100))
                .GetAwaiter().GetResult();
            Note($"table data: rows={shotRows.TotalCount}, columns={shotRows.Columns.Count}");
            if (shotRows.TotalCount != 2 || shotRows.Columns.Count != 3)
            {
                throw new InvalidOperationException(
                    $"表数据截图前应有 2 行 3 列，实际 {shotRows.TotalCount} 行 {shotRows.Columns.Count} 列。");
            }

            TryDelete(shotDatabasePath);

            // 换列宽与重新布局都要等两帧：先泵消息让布局跑完，再数方框。
            static void PumpFrames()
            {
                for (var frame = 0; frame < 3; frame++)
                {
                    Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(20);
                }
            }

            static void WaitForSchemaChildren(ArcSchemaNode node)
            {
                var wait = Stopwatch.StartNew();
                while (wait.ElapsedMilliseconds < 5000 && node.Children.Count == 0)
                {
                    Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(20);
                }
            }

            static void TryDelete(string path)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            Note("done");
            return 0;
        }
        catch (Exception ex)
        {
            log.AppendLine(ex.ToString());
            File.WriteAllText(Path.Combine(directory, "arc-shot.log"), log.ToString(), new UTF8Encoding(false));
            return 1;
        }
    }

    /// <summary>
    /// 点一下指定标签，断言选中项真的换了。
    /// </summary>
    /// <remarks>
    /// 坐标从窗口的 <see cref="MainWindow.GetTabCenter"/> 取，不写死像素：
    /// 这一版的标签条被挪到了「资源管理器右侧 + 标题栏下方」，任何一次布局调整都会让旧坐标失效。
    /// 点完把指针挪到空白处：留在标签上会弹标题提示气泡，截图里就是一块盖住编辑器的浮层，
    /// 拿去做像素比对会被误判成「界面变了」。
    /// </remarks>
    private static void ClickTab(
        MainWindow window,
        ShellViewModel shell,
        ArcDocument expected,
        int index,
        Action<string> note)
    {
        var point = window.GetTabCenter(index)
            ?? throw new InvalidOperationException($"第 {index} 个标签还没完成布局，拿不到坐标。");

        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(new Point(680, 420), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        note($"click at {point}: selected={shell.Documents.SelectedDocument?.Title}, expected={expected.Title}");
        if (!ReferenceEquals(shell.Documents.SelectedDocument, expected))
        {
            throw new InvalidOperationException(
                $"点击标签没有切换选中项（当前是 {shell.Documents.SelectedDocument?.Title ?? "(无)"}）。");
        }
    }

    /// <summary>
    /// 切输出区页签并等它把内容准备好。
    /// </summary>
    /// <remarks>
    /// 页签命令是 fire-and-forget（界面点击不能 await），内部会 <c>await Task.Run(...)</c> 再回到界面线程。
    /// 这里循环 <see cref="Dispatcher.UIThread.RunJobs"/> 把续体泵出来——既不死锁，也真的等到内容就绪，
    /// 否则截图拍到的会是「正在反编译…」那一帧。
    /// </remarks>
    private static void SelectOutputTab(ArcDocument document, OutputTab tab, Action<string> note)
    {
        var item = document.Output.Tabs.First(candidate => candidate.Tab == tab);
        item.SelectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < 8000)
        {
            if (IsTabReady(document.Output, tab))
            {
                note($"tab {tab} ready in {stopwatch.ElapsedMilliseconds} ms");
                return;
            }

            Thread.Sleep(15);
            Dispatcher.UIThread.RunJobs();
        }

        note($"tab {tab} 超时（8s），按当前状态截图");
    }

    private static bool IsTabReady(OutputPanelModel output, OutputTab tab) => tab switch
    {
        OutputTab.Expression => output.HasExpressionText || output.ExpressionHint.Length > 0,
        OutputTab.Sql => output.HasSqlText || output.SqlHint.Length > 0,
        OutputTab.Inspection => !output.Inspection.IsLoading
            && (output.Inspection.Methods.Count > 0 || output.Inspection.EmptyHint.Length > 0),
        OutputTab.Syntax => output.Syntax.Rows.Count > 0 || output.Syntax.Hint.Length > 0,
        _ => true,
    };

    /// <summary>
    /// 在界面线程上把一条异步动作泵到完成：调试启动/停止要改控件集合，
    /// 丢到线程池上跑会撞 <c>VerifyAccess</c>。
    /// </summary>
    private static void RunPumped(Func<Task> action)
    {
        var task = action();
        var stopwatch = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (stopwatch.ElapsedMilliseconds > 30000)
            {
                throw new TimeoutException("异步动作在 30 秒内没有完成。");
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }

        task.GetAwaiter().GetResult();
    }

    /// <summary>等 DAP 的 stopped 事件：调用栈/变量要等它回来才非空。</summary>
    private static void WaitForDebugPause(ArcDocument document)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!document.Debug.IsPaused && document.Debug.IsActive && stopwatch.ElapsedMilliseconds < 5000)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>短时间泵消息：单步命令是异步的，等它把新的 stopped 事件投递回来。</summary>
    private static void PumpDebug(int milliseconds)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < milliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }
    }

    private static ArcSampleNode? FirstSampleFile(IEnumerable<ArcSampleNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.Sample is not null)
            {
                return node;
            }

            if (FirstSampleFile(node.Children) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static void Capture(MainWindow window, ShellViewModel shell, string path, bool dark, Action<string> note)
    {
        // 主题走两条路：Arc 的 Appearance 决定控件外观，窗口自己把 RequestedThemeVariant 切过去，
        // AvaloniaEdit 的默认前景色与自绘样式才跟着变。只做一半，界面就会有一半停在旧主题里。
        shell.Settings.IsDarkTheme = dark;
        ArcTheme.Apply(theme => theme.Appearance(dark ? ArcAppearance.Dark : ArcAppearance.Light));
        Dispatcher.UIThread.RunJobs();

        var size = new Size(window.Width, window.Height);
        window.Measure(size);
        window.Arrange(new Rect(size));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var frame = window.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("离屏渲染没有返回帧。");
        frame.Save(path, PngBitmapEncoderOptions.Default);
        note($"{(dark ? "dark" : "light")}: {frame.PixelSize}");
    }

    private static void CaptureWindow(Window window, string path, Action<string> note)
    {
        ArcTheme.Apply(theme => theme.Appearance(ArcAppearance.Light));
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = ThemeVariant.Light;
        }

        window.Show();
        Dispatcher.UIThread.RunJobs();

        // 表数据窗口在 Opened 里异步取数：只泵一轮消息会拍到空网格。
        for (var pump = 0; pump < 20; pump++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }

        var size = new Size(window.Width, window.Height);
        window.Measure(size);
        window.Arrange(new Rect(size));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var frame = window.CaptureRenderedFrame()
            ?? throw new InvalidOperationException($"离屏渲染没有返回帧：{path}");
        frame.Save(path, PngBitmapEncoderOptions.Default);
        note($"{Path.GetFileName(path)}: {frame.PixelSize}");

        window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    private static void CaptureOptionsDialog(string path, Action<string> note)
    {
        ArcTheme.Apply(theme => theme.Appearance(ArcAppearance.Light));
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = ThemeVariant.Light;
        }

        var dialog = new OptionsDialog(new ArcPreferences
        {
            Culture = "zh-Hans",
            ProcessIsolation = true,
            ShowResultsPanel = true,
        });
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var size = new Size(540, 520);
        dialog.Measure(size);
        dialog.Arrange(new Rect(size));
        dialog.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var frame = dialog.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("选项对话框离屏渲染没有返回帧。");
        frame.Save(path, PngBitmapEncoderOptions.Default);
        note($"options: {frame.PixelSize}");

        dialog.Close();
        Dispatcher.UIThread.RunJobs();
    }

    private static string? ArgumentValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
