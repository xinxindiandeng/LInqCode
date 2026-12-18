using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Services.Instructions;
using LinqCode.Core.Charts;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Arc.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{
    /// <summary>--shot 的共享状态：拆方法前它们是 Run 的局部变量，行为一字未改。</summary>
    private sealed partial class ShotSession
    {
        public void PrepareServices(ServiceProvider provider)
        {
            _documents = provider.GetRequiredService<ArcDocumentHost>();
            var plugins = provider.GetRequiredService<ArcPluginService>();
            _explorer = provider.GetRequiredService<ArcExplorerService>();
            _connections = provider.GetRequiredService<ArcConnectionService>();
            _schema = provider.GetRequiredService<ArcSchemaService>();
            _ai = provider.GetRequiredService<ArcAiAssistantService>();
            _instructions = provider.GetRequiredService<ArcInstructionService>();
            _shell = new ShellViewModel(
                _documents,
                plugins,
                _explorer,
                preferences: null,
                _connections,
                _schema,
                _ai,
                _instructions,
                provider.GetRequiredService<ITableDataService>());

            // 数据库对话框要有真数据可看：临时建一个库、一张表、两行，截图里才能验收列与数据。
            _tableData = provider.GetRequiredService<ITableDataService>();
            _shotDatabasePath = Path.Combine(
                Path.GetTempPath(),
                $"{ArcConnectionService.VerificationDatabasePrefix}{Guid.NewGuid():N}.db");
            _shotConnection = Task.Run(() => _connections.CreateDatabaseAsync(_shotDatabasePath))
                .GetAwaiter().GetResult();
            _shotConnectionString = Task.Run(() => _connections.ResolveConnectionStringAsync(_shotConnection))
                .GetAwaiter().GetResult();
            Task.Run(async () =>
            {
                await _tableData.CreateTableAsync(_shotConnectionString, new TableSchemaInfo("Contacts",
                [
                    new TableColumnInfo("Id", "INTEGER", IsNullable: false, IsPrimaryKey: true, IsAutoIncrement: true),
                    new TableColumnInfo("Name", "TEXT"),
                    new TableColumnInfo("City", "TEXT"),
                ]));
                await _tableData.InsertRowAsync(_shotConnectionString, "Contacts", [null, "Alice", "Hangzhou"]);
                await _tableData.InsertRowAsync(_shotConnectionString, "Contacts", [null, "Bob", "Shanghai"]);
            }).GetAwaiter().GetResult();
            _note($"shot database ready: {_shotDatabasePath}");
        }

        public void PrepareDocuments()
        {
            // 造三个标签：第一个跑出真实结果（截图里要看得见表格），
            // 第二个故意跑 SQL（标签上会出现红点，验证状态点确实按文档区分），第三个留空。
            _first = _documents.SelectedDocument
                ?? throw new InvalidOperationException("文档宿主开局应该自带一个文档。");
            _note("running query 1");
            // 与 smoke 同款：直接同步等，不套 Task.Run——套了会把续体调度回被 GetResult
            // 堵住的线程，第一发查询就死锁（实测卡在 running query 1，120 秒无进展）。
            _first.RunAsync().GetAwaiter().GetResult();
            _note($"query 1 done: {_first.Results.Count} items, {_first.StatusText}");

            _second = _documents.NewDocument("SELECT * FROM Orders");
            _second.RunAsync().GetAwaiter().GetResult();
            _note($"query 2 done: {_second.Results.Count} items, {_second.StatusText}");

            // 纯表格标签：结果全是表格 → 走原生 DataGrid（混合输出走的是块列表，两条路都要有图）。
            _gridOnly = _documents.NewDocument(GridOnlyCode);
            _gridOnly.RunAsync().GetAwaiter().GetResult();
            _note($"query 3 done: {_gridOnly.Results.Count} items, {_gridOnly.StatusText}, gridOnly={_gridOnly.Output.IsGridOnly}");

            // 表达式标签：表达式树页签只有这种查询才有内容。
            _expression = _documents.NewDocument("Enumerable.Range(1, 5).Sum()");
            _expression.Language = "C# Expression";
            _expression.RunAsync().GetAwaiter().GetResult();
            _note($"query 4 done: {_expression.Results.Count} items, {_expression.StatusText}");

            // 图表标签：三种图形同屏，验证结果块列表里的自绘控件真的画出了像素。
            _chart = _documents.NewDocument(ChartCode);
            _chart.RunAsync().GetAwaiter().GetResult();
            _note($"query 5 done: {_chart.Results.Count} items, {_chart.StatusText}, gridOnly={_chart.Output.IsGridOnly}");

            _pie = _documents.NewDocument(PieCode);
            _pie.RunAsync().GetAwaiter().GetResult();
            _note($"query 6 done: {_pie.Results.Count} items, {_pie.StatusText}");

            _kinds = _documents.NewDocument(ChartKindsCode);
            _kinds.RunAsync().GetAwaiter().GetResult();
            _note($"query 7 done: {_kinds.Results.Count} items, {_kinds.StatusText}");

            _radarFunnel = _documents.NewDocument(RadarFunnelCode);
            _radarFunnel.RunAsync().GetAwaiter().GetResult();
            _note($"query 8 done: {_radarFunnel.Results.Count} items, {_radarFunnel.StatusText}");

            _dualAxis = _documents.NewDocument(DualAxisCode);
            _dualAxis.RunAsync().GetAwaiter().GetResult();
            _note($"query 9 done: {_dualAxis.Results.Count} items, {_dualAxis.StatusText}");

            _scroller = _documents.NewDocument(ScrollCode);
            _scroller.RunAsync().GetAwaiter().GetResult();
            _note($"query 10 done: {_scroller.Results.Count} items, {_scroller.StatusText}");

            // 嵌套折叠标签：三层对象，折叠命令的效果只能在这种结构上验。
            _nested = _documents.NewDocument(NestedCode);
            _nested.RunAsync().GetAwaiter().GetResult();
            _note($"query 11 done: {_nested.Results.Count} items, {_nested.StatusText}, gridOnly={_nested.Output.IsGridOnly}");

            // 控件块标签：Arc 没有 WebView，控件靠原生模板还原；这一发的结果就是那条证据。
            _controls = _documents.NewDocument(ControlsCode);
            _controls.RunAsync().GetAwaiter().GetResult();
            _note($"query 12 done: {_controls.Results.Count} items, {_controls.StatusText}");

            _documents.NewDocument();
            _documents.Select(_first);

            // 资源管理器列一次脚本目录（截图里能看出「我的脚本 / 示例」两页签与空态提示）。
            _explorer.Reload();
            _shell.IsSamples = false;
            _note($"tabs ready: {_documents.Documents.Count}, selected={_documents.SelectedDocument?.Title}");
        }

        public void SetupWindow()
        {
            AppBuilder.Configure<App>()
                      .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                      // headless 只提供窗口与输入，真正把像素画出来还是要靠 Skia。
                      .UseSkia()
                      .UseArcApp()
                      .SetupWithoutStarting();
            _note("avalonia ready");
            _uiReady = true;

            _window = new MainWindow { DataContext = _shell };
            _window.Show();
            Dispatcher.UIThread.RunJobs();
            _note("window shown");

            // 布局门禁：可见且有文本却排不出可视行 = 行定义被压塌。
            // 这种故障界面上只是「一片白」，没人报错、截图也照样生成，必须显式判。
            _note("editor: " + _window.DescribeEditorForVerification());
            if (_window.EditorViewportIsCollapsed())
            {
                throw new InvalidOperationException(
                    "编辑器可见且有文本，却排不出可视行：" + _window.DescribeEditorForVerification());
            }
            // 缩进设置到底有没有落到 AvaloniaEdit：改壳层状态再读回编辑器内部选项。
            // 中间那层（ArcShellSettings → DocumentPane.ApplyIndentOptions）漏接时，
            // 设置弹窗照样能保存、日志照样好看，只是按 Tab 永远插 4 个空格。
            var indentBefore = _window.SelectedEditorIndent();
            _shell.Settings.TabSize = 2;
            _shell.Settings.UseSpaces = false;
            Dispatcher.UIThread.RunJobs();
            var indentChanged = _window.SelectedEditorIndent();
            _shell.Settings.TabSize = indentBefore.TabSize;
            _shell.Settings.UseSpaces = indentBefore.UseSpaces;
            Dispatcher.UIThread.RunJobs();
            var indentRestored = _window.SelectedEditorIndent();
            _note($"editor indent: before={indentBefore}, changed={indentChanged}, restored={indentRestored}");
            if (indentChanged != (2, false) || indentRestored != indentBefore)
            {
                throw new InvalidOperationException(
                    $"缩进设置没有下发到编辑器：before={indentBefore}, changed={indentChanged}, restored={indentRestored}");
            }
        }
    }
}
