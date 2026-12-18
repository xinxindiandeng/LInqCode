using System.IO;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Shell;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{
    /// <summary>--shot 的共享状态：拆方法前它们是 Run 的局部变量，行为一字未改。</summary>
    private sealed partial class ShotSession
    {
        public void CaptureShellPages()
        {
            Capture(_window, _shell, Path.Combine(_directory, "arc-ui-light.png"), dark: false, _note);
            Capture(_window, _shell, Path.Combine(_directory, "arc-ui-dark.png"), dark: true, _note);

            // 两张图只能证明「排版对」，「点标签能不能切」证明不了。
            // 这里用 headless 的输入注入点一下第二个标签：它走的是真实的路由与事件冒泡，
            // 正好覆盖 MainWindow 里那段「从 e.Source 往上找文档」的 code-behind。
            ClickTab(_window, _shell, _documents.Documents[1], 1, _note);
            Capture(_window, _shell, Path.Combine(_directory, "arc-ui-tab2.png"), dark: false, _note);

            // 再点回第一个标签：面板是常驻实例，切回来应该跟切走前一模一样。
            // 这张图与 arc-ui-light.png 做像素比对，就是「编辑器状态没被换掉」的证据。
            ClickTab(_window, _shell, _first, 0, _note);
            Capture(_window, _shell, Path.Combine(_directory, "arc-ui-back.png"), dark: false, _note);

            // 查找/替换条：证明"命中高亮 + 当前命中取色 + 按钮布局"三件事在一张图里都成立。
            // 命中数进日志，截图只负责"看起来对不对"。
            var findMatches = _window.OpenFindBarForVerification("Dump", "Dump()");
            _note($"find bar: matches={findMatches}");
            if (findMatches == 0)
            {
                throw new InvalidOperationException("查找条没有命中任何一处，高亮无从验证。");
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-find-replace.png"), dark: false, _note);
            _window.CloseFindBarForVerification();
            Dispatcher.UIThread.RunJobs();

            // 示例页：与 WPF 共用 samples 目录，按目录树呈现；顺便打开第一个文件，
            // 证明双击节点确实能落到标签上（语言识别也在这一步顺带记进日志）。
            _shell.IsSamples = true;
            Dispatcher.UIThread.RunJobs();
            var firstSample = FirstSampleFile(_explorer.SampleNodes);
            _note($"samples: roots={_explorer.SampleNodes.Count}, files={_explorer.Samples.Count}, first={firstSample?.Name}");
            Capture(_window, _shell, Path.Combine(_directory, "arc-samples.png"), dark: false, _note);
            if (firstSample is not null)
            {
                var opened = _shell.OpenSample(firstSample);
                _note($"sample opened: {opened?.Title}, language={opened?.Language}");
                _documents.Select(_first);
            }

            _shell.IsSamples = false;
            Dispatcher.UIThread.RunJobs();
        }

        public void CaptureOutputTabs()
        {
            // ===== 输出面板各页签 =====
            // 表格页：纯表格结果才走 DataGrid，所以单独挑那个标签。
            ClickTab(_window, _shell, _gridOnly, 2, _note);
            SelectOutputTab(_gridOnly, OutputTab.Results, _note);
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-grid.png"), dark: false, _note);
            var (columns, rows) = _window.SelectedOutputGrid();
            _note($"grid: columns={columns}, rows={rows}");
            if (columns == 0 || rows == 0)
            {
                throw new InvalidOperationException($"结果表格没有建出列或行（columns={columns}, rows={rows}）。");
            }

            ClickTab(_window, _shell, _expression, 3, _note);
            SelectOutputTab(_expression, OutputTab.Expression, _note);
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-expression.png"), dark: false, _note);

            // ===== 结果区分屏与全屏 =====
            // 先切回表格那个标签：上一步拍的是表达式标签，分屏状态建在别的文档上就拍不出来。
            ClickTab(_window, _shell, _gridOnly, 2, _note);
            // 分屏：主面板停表格；副面板默认被挪到下一个页签，这里切回表格——
            // 两块都渲染出表格才能证明「真的分成了两块」，而不是右半边空白。
            _gridOnly.SplitResultsVerticallyCommand.Execute(null);
            _gridOnly.SecondaryOutput?.SelectTabWithoutLoading(OutputTab.Results);
            Dispatcher.UIThread.RunJobs();
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-results-split.png"), dark: false, _note);
            _note($"results split: layout={_gridOnly.ResultsLayout}, "
                + $"panes={(_gridOnly.SecondaryOutput is null ? 0 : 2)}, "
                + $"primary={_gridOnly.Output.SelectedTab}, secondary={_gridOnly.SecondaryOutput?.SelectedTab}, "
                + $"results={_gridOnly.Output.ResultSets.Count}/{_gridOnly.SecondaryOutput?.ResultSets.Count}");
            if (_gridOnly.SecondaryOutput is not { } splitPane || splitPane.ResultSets.Count == 0)
            {
                throw new InvalidOperationException(
                    $"分屏后副面板没有结果（{(_gridOnly.SecondaryOutput is null ? "面板未创建" : "结果集为空")}）。");
            }

            // 全屏：工具栏与编辑器压平，结果区吃满整块面板（状态栏保留，作为退出入口提示）。
            _gridOnly.ToggleResultsFullScreenCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-results-fullscreen.png"), dark: false, _note);
            _note($"results full screen: enabled={_gridOnly.IsResultsFullScreen}, "
                + $"split={_gridOnly.IsResultsSplit}");

            // 复盘：后面的截图仍按单面板、非全屏的排版拍。
            _gridOnly.ToggleResultsFullScreenCommand.Execute(null);
            _gridOnly.SplitResultsVerticallyCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            if (_gridOnly.IsResultsFullScreen || _gridOnly.IsResultsSplit)
            {
                throw new InvalidOperationException("布局没有复原，后续截图会被带偏。");
            }
        }

        public void CaptureNesting()
        {
            // ===== 嵌套折叠（Collapse Results To N Nesting Levels）=====
            // 折叠是「看」的状态：改层级只重排已有结果、不重跑查询，所以同一个文档先拍展开态、
            // 再折到 0 层拍第二张 —— 两张对照才看得出「哪一格被折成了 客户 {3}」。
            // 标签已经有 11 个，标签条放不下最后一个，靠坐标点会点到隔壁去；
            // 这里只关心「这块结果区长什么样」，直接切选中项（标签点击本身別处已经验过）。
            _documents.Select(_nested);
            Dispatcher.UIThread.RunJobs();
            _note($"nesting tab: selected={_documents.SelectedDocument?.Title}, expected={_nested.Title}");
            if (!ReferenceEquals(_documents.SelectedDocument, _nested))
            {
                throw new InvalidOperationException("嵌套折叠标签没有切到前台，截图会拍到别的文档。");
            }

            SelectOutputTab(_nested, OutputTab.Results, _note);
            Dispatcher.UIThread.RunJobs();
            var expandedCell = NestedCell(_nested);
            _note($"results nesting: expanded=\"{expandedCell}\"");
            Capture(_window, _shell, Path.Combine(_directory, "arc-results-nested.png"), dark: false, _note);

            ApplyNesting(_nested, 0);
            var collapsedCell = NestedCell(_nested);
            _note($"results nesting: level={_nested.ResultsNestingLevel}, collapsed=\"{collapsedCell}\"");
            if (string.Equals(expandedCell, collapsedCell, StringComparison.Ordinal)
                || !collapsedCell.Contains('{'))
            {
                // 只拍图分不清「折了」与「本来就没内容」：这一格必须变成「客户 {3}」。
                throw new InvalidOperationException(
                    $"折叠到 0 层没有生效（展开=「{expandedCell}」，折叠=「{collapsedCell}」）。");
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-results-nesting.png"), dark: false, _note);
        }

        public void CaptureControls()
        {
            // ===== 控件块（Arc 原生控件宿主）=====
            // WPF 把控件交给 WebView2 渲染；Arc 没有等价 WebView，靠 ControlResult + 原生模板还原。
            // 只拍图会分不清「控件画出来了」与「又塌成一行文字」，所以先断言解析产物。
            _documents.Select(_controls);
            Dispatcher.UIThread.RunJobs();
            SelectOutputTab(_controls, OutputTab.Results, _note);
            Dispatcher.UIThread.RunJobs();

            var blocks = _controls.Results.OfType<ControlResult>().ToArray();
            var nodes = blocks.SelectMany(block => block.Nodes).ToArray();
            _note($"controls: blocks={blocks.Length}, nodes={nodes.Length}, "
                + $"kinds={string.Join(',', nodes.Select(node => node.GetType().Name))}");
            if (blocks.Length == 0)
            {
                throw new InvalidOperationException("控件块没有还原成 ControlResult（可能又塌成了 TextResult）。");
            }

            // Ready 是反向通道的第一跳：没人认领（查询标识没登记上）会把整块标灰。
            // 这一条同时守「控件块画出来了」与「事件通道接上了」。
            if (blocks.Any(block => block.IsDead))
            {
                throw new InvalidOperationException("控件块已被标灰：Ready 事件没有被脚本侧认领。");
            }

            // 七种控件必须都在：少一种就说明某个形态被解析器下钻丢了。
            foreach (var kind in new[]
            {
                "TextBoxNode", "ButtonNode", "CheckNode", "SelectNode", "RangeNode", "HyperlinkNode", "MultiSelectNode",
            })
            {
                if (!nodes.Any(node => node.GetType().Name == kind))
                {
                    throw new InvalidOperationException($"控件块里缺 {kind}。");
                }
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-out-controls.png"), dark: false, _note);
        }
    }
}
