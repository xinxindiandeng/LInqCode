using System.IO;
using Avalonia.Controls;
using Avalonia.Headless;
using LinqCode.Abstractions.Connections;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Shell;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{
    /// <summary>--shot 的共享状态：拆方法前它们是 Run 的局部变量，行为一字未改。</summary>
    private sealed partial class ShotSession
    {
        public void CaptureSettingsAndReferences()
        {
            // 设置弹窗：XAML 能编译不代表运行时资源取得到，真开一次并截两张（分类页 + 搜索命中）。
            CaptureSettingsDialog(_directory, _note);

            // 引用与属性：三份清单同屏，顺便验证「存在的引用 / 缺失的引用」判定没搞反。
            CaptureReferencesDialog(Path.Combine(_directory, "arc-references.png"), _note);
        }

        public void CaptureConnectionsAndAi()
        {
            // ===== 新功能：连接树、AI 页、指令助手、AI 设置 =====
            ClickTab(_window, _shell, _first, 0, _note);
            if (_schema.Roots.FirstOrDefault() is { } root)
            {
                root.IsExpanded = true;
                WaitForSchemaChildren(root);
                if (root.Children.FirstOrDefault() is { } database)
                {
                    database.IsExpanded = true;
                    WaitForSchemaChildren(database);
                }
            }

            _note($"schema: roots={_schema.Roots.Count}, "
                + $"firstChildren={_schema.Roots.FirstOrDefault()?.Children.Count}, "
                + $"grandChildren={_schema.Roots.FirstOrDefault()?.Children.FirstOrDefault()?.Children.Count}, "
                + $"sample={_connections.FindByName(ArcConnectionService.SampleConnectionName)?.Description}");
            Capture(_window, _shell, Path.Combine(_directory, "arc-connections.png"), dark: false, _note);

            _shell.ShowAiPanel();
            PumpFrames();
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-ai.png"), dark: false, _note);

            CaptureWindow(
                new InstructionAssistantWindow(_instructions),
                Path.Combine(_directory, "arc-instruction.png"),
                _note);
            CaptureWindow(
                new AiSettingsDialog(_ai),
                Path.Combine(_directory, "arc-ai-settings.png"),
                _note);

            // ===== 数据库工具对话框 =====
            CaptureWindow(
                new CreateTableWindow(_tableData, _shotConnectionString),
                Path.Combine(_directory, "arc-db-create-table.png"),
                _note);
            CaptureWindow(
                new TableDataWindow(_tableData, _shotConnectionString, "Contacts"),
                Path.Combine(_directory, "arc-db-table-data.png"),
                _note);
            // 数据库管理窗口：左边表清单 + 右边预览，验收「增删改查」的入口是可见的，不只在右键菜单里。
            CaptureWindow(
                new DatabaseManagerWindow(_connections, _tableData, _shotConnection),
                Path.Combine(_directory, "arc-db-manager.png"),
                _note);

            // 连接管理器：临时造一条「库文件已删」的连接，验收「文件缺失」徽标与「清理失效连接」按钮。
            // 只写进本轮隔离的数据根，截图后立刻删掉，不会流到用户仓库。
            var staleProbe = Task.Run(() => _connections.SaveAsync(new ConnectionInfo
            {
                Name = "deleted-database",
                DriverId = KnownDrivers.Sqlite,
                ConnectionString = $"Data Source={Path.Combine(Path.GetTempPath(), "lp-shot-gone.db")}",
            })).GetAwaiter().GetResult();
            CaptureWindow(
                new ConnectionsDialog(_connections, _schema),
                Path.Combine(_directory, "arc-connections-dialog.png"),
                _note);
            Task.Run(() => _connections.DeleteAsync(staleProbe)).GetAwaiter().GetResult();
            var shotRows = Task.Run(() => _tableData.LoadRowsAsync(_shotConnectionString, "Contacts", 0, 100))
                .GetAwaiter().GetResult();
            _note($"table data: rows={shotRows.TotalCount}, columns={shotRows.Columns.Count}");
            if (shotRows.TotalCount != 2 || shotRows.Columns.Count != 3)
            {
                throw new InvalidOperationException(
                    $"表数据截图前应有 2 行 3 列，实际 {shotRows.TotalCount} 行 {shotRows.Columns.Count} 列。");
            }

            TryDelete(_shotDatabasePath);
        }

        /// <summary>
        /// 帮助中心与反馈：§3.9 这批只有单测，没有「真把窗口造出来」的离屏证据。
        /// 这里顺带断言主题数与正文非空 —— 本地化键漏一条时窗口照样打开，只是正文是键名，光看缩略图看不出来。
        /// </summary>
        public void CaptureHelpAndFeedback()
        {
            CaptureHelpDialog(Path.Combine(_directory, "arc-help.png"), _note);
            CaptureFeedbackDialog(Path.Combine(_directory, "arc-feedback.png"), _note);
        }

        public void CaptureHeaderRoundTrip()
        {
            // 放在最后：新建文档会改变标签下标，前面那些按下标点击标签的截图会被打乱。

            // 对话框的落盘口与菜单共用 EditHeader：写完头部必须立刻出现在编辑器文本里，
            // 否则用户点确定后看不到任何变化，下次保存也写不进 .linq。
            var headerDoc = _documents.NewDocument("1 + 1");
            headerDoc.EditHeader(header =>
            {
                header.References.Add("libs/Missing.Plugin.dll");
                header.Namespaces.Add("System.Text.Json");
                header.RemoveNamespaces.Add("System.Xml");
            });
            _note($"header refs: {string.Join("|", headerDoc.AssemblyReferences)}, "
                + $"ns={string.Join("|", headerDoc.Namespaces)}, removed={string.Join("|", headerDoc.RemovedNamespaces)}");
            if (headerDoc.AssemblyReferences.Count != 1
                || !headerDoc.Namespaces.Contains("System.Text.Json")
                || !headerDoc.Code.Contains("<Reference>libs/Missing.Plugin.dll</Reference>", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "文件头写回没有落到编辑器文本：AssemblyReferences/Namespaces 与 Code 不一致。");
            }
        }
    }
}
