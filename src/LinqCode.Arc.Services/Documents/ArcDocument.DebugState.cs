using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;

namespace LinqCode.Arc.Services.Documents;

public partial class ArcDocument
{
    /// <summary>调试面板模型（状态、断点、调用栈、变量、适配器输出）。</summary>
    public ArcDebugController Debug { get; }

    /// <summary>用户断点行号（1 基），始终升序；编辑器边栏与 F9 都改这个集合。</summary>
    public ObservableCollection<int> Breakpoints { get; } = new();

    /// <summary>被「禁用全部断点」挂起的行号：仍显示在边栏/面板里，但不下发给调试器。</summary>
    public ObservableCollection<int> DisabledBreakpoints { get; } = new();

    /// <summary>当前调试会话验证通过的断点行号；边栏据此画实心点。</summary>
    /// <remarks>由会话侧整体替换（见 <see cref="BulkObservableCollection{T}.ReplaceAll"/>），编辑器订阅的集合实例不变。</remarks>
    public BulkObservableCollection<int> VerifiedBreakpoints { get; } = new();

    public bool HasBreakpoints => Breakpoints.Count > 0;

    /// <summary>本标签是否正在调试（由调试器会话驱动）。</summary>
    public bool IsDebugging
    {
        get => _isDebugging;
        internal set => SetProperty(ref _isDebugging, value);
    }

    /// <summary>当前暂停行（1 基，0 表示没有）：编辑器背景高亮它。</summary>
    public int ExecutionLine
    {
        get => _executionLine;
        set
        {
            if (SetProperty(ref _executionLine, value))
            {
                RaisePropertyChanged(nameof(HasExecutionPoint));
            }
        }
    }

    /// <summary>是否有可跳转的暂停行（脚本菜单「跳到执行点」据此置灰）。</summary>
    public bool HasExecutionPoint => ExecutionLine > 0;

    /// <summary>
    /// 本脚本是否启用「我的扩展库」（头部 <c>DisableMyExtensions</c> 的取反）。
    /// 与其它头部字段一样改写文本、保存时才落盘，下一次编译才生效。
    /// </summary>
    public bool MyExtensionsEnabled
    {
        get => !HeaderSnapshot.DisableMyExtensions;
        set
        {
            if (value == MyExtensionsEnabled)
            {
                return;
            }

            EditHeader(header => header.DisableMyExtensions = !value);
            RaisePropertyChanged();
        }
    }

    /// <summary>要求编辑器跳到某行（双击调用栈/断点用）；同一行重复请求也要触发。</summary>
    public int NavigationLine
    {
        get => _navigationLine;
        private set => SetProperty(ref _navigationLine, value);
    }

    public void RequestNavigation(int line)
    {
        NavigationLine = 0;
        NavigationLine = line;
    }

    /// <summary>切换断点：再点一次同一行就移除。</summary>
    public void ToggleBreakpoint(int line)
    {
        if (line < 1)
        {
            return;
        }

        // 已禁用的断点不在启用集合里：再点一次应当删掉它，而不是加出一个重复断点。
        if (DisabledBreakpoints.Remove(line))
        {
            return;
        }

        if (!Breakpoints.Remove(line))
        {
            // 保持升序，调试面板与边栏的视觉顺序才稳定。
            var index = 0;
            while (index < Breakpoints.Count && Breakpoints[index] < line)
            {
                index++;
            }

            Breakpoints.Insert(index, line);
        }
    }

    public void RemoveBreakpoint(int line) => Breakpoints.Remove(line);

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
        // 边栏的实心点来自验证集合，断点都没了它也不该留着。
        VerifiedBreakpoints.ClearAll();
    }

    private void OnBreakpointsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RaisePropertyChanged(nameof(HasBreakpoints));
        Debug.OnBreakpointsChanged(this);
    }

    private void OnDebugPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ArcDebugController.IsActive))
        {
            return;
        }

        // 调试状态也反映到全局状态栏：输出区折叠时用户仍能看到「调试中 / 已停止」。
        RunCommand.RaiseCanExecuteChanged();
        if (Debug.IsActive)
        {
            StatusText = Loc("Debug.Running", "调试中…");
        }
        else if (IsDebugging)
        {
            StatusText = Loc("Debug.Finished", "调试结束");
        }
    }

}
