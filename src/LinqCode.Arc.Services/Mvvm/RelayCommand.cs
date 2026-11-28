using System.Windows.Input;

namespace LinqCode.Arc.Services.Mvvm;

/// <summary>
/// 一个命令：既能包同步动作，也能包异步动作。
/// </summary>
/// <remarks>
/// 异步动作的「进行中」由命令自己守住：按钮灰掉与被调用方无关，
/// 否则连点两次 <c>F5</c> 会往同一个会话里塞两次执行。
/// <para>
/// <see cref="ICommand"/> 来自 <c>System.Windows.Input</c> 命名空间，但它在 BCL 里
/// （System.ObjectModel），不属于 WPF；所以本层用它不构成界面依赖。
/// </para>
/// </remarks>
public sealed class RelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private bool _running;

    public RelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(() =>
        {
            execute();
            return Task.CompletedTask;
        }, canExecute)
    {
        ArgumentNullException.ThrowIfNull(execute);
    }

    public event EventHandler? CanExecuteChanged;

    /// <summary>命令异常兜底：async void 的异常直达调度器，会话已释放等预期竞态
    /// 不该靠全局兜底处理器，而且「按钮灰了没恢复」比异常本身更难排查。</summary>
    public event EventHandler<Exception>? ExecutionFailed;

    private static Action<Exception>? _defaultExecutionFailed;

    /// <summary>实例级 <see cref="ExecutionFailed"/> 无人订阅时的兜底出口；
    /// 组合根（LinqCode.Arc）启动时接入异常日志，避免命令异常被静默吞掉。</summary>
    public static Action<Exception>? DefaultExecutionFailed
    {
        get => _defaultExecutionFailed;
        set => _defaultExecutionFailed = value;
    }

    public bool CanExecute(object? parameter) => !_running && (_canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        _running = true;
        RaiseCanExecuteChanged();
        try
        {
            await _execute().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // finally 已复位 _running 并恢复按钮；这里只负责不让异常裸奔到调度器。
            var handler = ExecutionFailed;
            if (handler is not null)
            {
                handler(this, ex);
            }
            else
            {
                DefaultExecutionFailed?.Invoke(ex);
            }
        }
        finally
        {
            _running = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
