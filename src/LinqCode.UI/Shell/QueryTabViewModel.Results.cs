using System.Collections.ObjectModel;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Layout;

namespace LinqCode.UI.Shell;

// 结果区可见性与布局：HasResults(内容事实) 与 ResultsPanelEnabled(视图决定) 是两回事，
// 两者合成为 IsResultsPanelShown 供界面绑定；RaiseResultsState 是唯一合成点，改任一个输入都要过它。
public sealed partial class QueryTabViewModel
{
    public bool HasResults =>
        _hasShownResults || Chunks.Count > 0 || IsRunning || IsDebugging || HasDebugSession;

    /// <summary>结果区一旦显示就保持到用户手动折叠，避免运行/调试结束后自动收起。</summary>
    public bool HasShownResults => _hasShownResults;

    /// <summary>
    /// 结果面板是否被隐藏（视图菜单 / 选项设置）。
    /// </summary>
    /// <remarks>
    /// 【为什么和 <see cref="HasResults"/> 分开】"有结果"是内容事实，"要不要看"是视图决定。
    /// 混成一个属性的话，隐藏面板会导致结果被当成不存在——再显示时内容已经丢了，
    /// 而且运行结束时的"自动展开"和用户的"我就是要它别弹"会互相打架。
    /// </remarks>
    public bool ResultsPanelEnabled
    {
        get => _resultsPanelEnabled;
        set
        {
            if (SetProperty(ref _resultsPanelEnabled, value))
            {
                OnPropertyChanged(nameof(IsResultsPanelShown));
            }
        }
    }

    /// <summary>结果面板此刻是否可见：有内容 **且** 没被隐藏。界面只认这一个。</summary>
    public bool IsResultsPanelShown => _resultsPanelEnabled && HasResults;

    /// <summary>结果区分屏方式。改它只通知界面重排行列，不碰结果数据。</summary>
    public ResultsPaneLayout ResultsLayout
    {
        get => _resultsLayout;
        set
        {
            if (SetProperty(ref _resultsLayout, value))
            {
                OnPropertyChanged(nameof(IsResultsSplit));
                OnPropertyChanged(nameof(IsResultsSplitVertically));
                OnPropertyChanged(nameof(IsResultsSplitHorizontally));
            }
        }
    }

    public bool IsResultsSplit => _resultsLayout.IsSplit();

    public bool IsResultsSplitVertically => _resultsLayout.IsVertical();

    public bool IsResultsSplitHorizontally => _resultsLayout == ResultsPaneLayout.SplitHorizontal;

    /// <summary>结果区全屏。与分屏正交：全屏状态下仍可分屏，两块一起占满。</summary>
    public bool IsResultsFullScreen
    {
        get => _isResultsFullScreen;
        set
        {
            if (SetProperty(ref _isResultsFullScreen, value))
            {
                OnPropertyChanged(nameof(IsToolbarRowVisible));
                OnPropertyChanged(nameof(IsEditorRowVisible));
            }
        }
    }

    /// <summary>全屏时工具栏与编辑器要一起藏掉；行高由转换器按这两个开关算。</summary>
    public bool IsToolbarRowVisible => !_isResultsFullScreen;

    public bool IsEditorRowVisible => !_isResultsFullScreen;

    public ObservableCollection<ResultChunk> Chunks { get; } = new();

    /// <summary>
    /// 结果区嵌套折叠层级：-1 = 全部展开，0-4 = 超过该层的表格折成 <c>类型 {n}</c>。
    /// </summary>
    /// <remarks>
    /// 挂在标签上而不是全局：两个标签各看各的结果，一个折了不该把另一个也折了 ——
    /// 与 Arc 端把层级记在文档上同一口径。折叠本身由内核 <c>ResultNesting</c> 做。
    /// </remarks>
    public int ResultsNestingLevel
    {
        get => _resultsNestingLevel;
        set => SetProperty(ref _resultsNestingLevel, LinqCode.Core.Results.ResultNesting.Clamp(value));
    }

    public ObservableCollection<int> Breakpoints { get; } = new();

    /// <summary>被「禁用全部断点」挂起的行号：仍显示在边栏/面板里，但不下发给调试器。</summary>
    public ObservableCollection<int> DisabledBreakpoints { get; } = new();

    public BulkObservableCollection<int> VerifiedBreakpoints { get; } = new();

    /// <summary>禁用全部：启用的行号整体移到禁用集合，调试器收到的断点集合随之变空。</summary>
    public void DisableAllBreakpoints()
    {
        if (Breakpoints.Count == 0)
        {
            return;
        }

        DisabledBreakpoints.Clear();
        foreach (var line in Breakpoints.ToArray())
        {
            DisabledBreakpoints.Add(line);
        }

        Breakpoints.Clear();
    }

    /// <summary>启用全部：禁用集合按升序放回启用集合。</summary>
    public void EnableAllBreakpoints()
    {
        if (DisabledBreakpoints.Count == 0)
        {
            return;
        }

        foreach (var line in DisabledBreakpoints.OrderBy(line => line).ToArray())
        {
            var index = 0;
            while (index < Breakpoints.Count && Breakpoints[index] < line)
            {
                index++;
            }

            Breakpoints.Insert(index, line);
        }

        DisabledBreakpoints.Clear();
    }

    /// <summary>清除全部：启用的与禁用的都删掉。</summary>
    public void ClearAllBreakpoints()
    {
        DisabledBreakpoints.Clear();
        Breakpoints.Clear();
    }

    public void AddChunk(ResultChunk chunk)
    {
        EnsureResultsVisible();

        // 可变槽位（DumpContainer）：同一槽只留最后一块。
        // 用「替换」而不是「删旧 + 追加」：替换只发一次 Replace 通知，
        // 结果区的滚动位置不会因为中间少了一条而跳走。
        if (chunk.Slot is { Length: > 0 } slot)
        {
            for (var i = 0; i < Chunks.Count; i++)
            {
                if (string.Equals(Chunks[i].Slot, slot, StringComparison.Ordinal))
                {
                    Chunks[i] = chunk;
                    return;
                }
            }
        }

        Chunks.Add(chunk);
    }

    /// <summary>显式显示结果区；之后只有用户手动折叠才会隐藏。</summary>
    public void EnsureResultsVisible()
    {
        if (_hasShownResults)
        {
            return;
        }

        _hasShownResults = true;
        OnPropertyChanged(nameof(HasShownResults));
        RaiseResultsState();
    }

    public void ClearResults()
    {
        Chunks.Clear();
        VerifiedBreakpoints.ClearAll();
        _executedSql = null;
        OnPropertyChanged(nameof(SqlText));
        ExecutionLine = 0;
        ElapsedMs = 0;
        StatusText = string.Empty;
        _compiledAssemblyPath = null;
        _inspection = null;
        _nativeInspection = null;
        _syntaxCode = null;
        _syntaxTree = null;
        HasDebugSession = false;
        OnPropertyChanged(nameof(Inspection));
        OnPropertyChanged(nameof(NativeInspection));
        OnPropertyChanged(nameof(HasInspection));
        OnPropertyChanged(nameof(SyntaxText));
        OnPropertyChanged(nameof(SyntaxTree));
        OnPropertyChanged(nameof(ExpressionTreeText));
    }

    /// <summary>切换到另一份文档时重置结果区，等下一次运行再显示。</summary>
    private void HideResults()
    {
        _hasShownResults = false;
        HasDebugSession = false;
        OnPropertyChanged(nameof(HasShownResults));
        RaiseResultsState();
    }

    /// <summary>结果面板的可见性由两个输入合成，改任一个都要同时通知两个属性，否则界面会停在旧状态。</summary>
    private void RaiseResultsState()
    {
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(IsResultsPanelShown));
    }
}
