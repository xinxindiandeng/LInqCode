using System.Windows.Input;

namespace Lp.Arc.Services.Mvvm;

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
        finally
        {
            _running = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
