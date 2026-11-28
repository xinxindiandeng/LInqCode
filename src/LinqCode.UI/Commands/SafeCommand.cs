using System.Windows.Input;

namespace LinqCode.UI.Commands;

/// <summary>统一捕获命令异常，保证单条命令失败不会击穿 UI。</summary>
public sealed class SafeCommand : ICommand
{
    private readonly ICommand _inner;
    private readonly Action<Exception>? _onError;

    public SafeCommand(ICommand inner, Action<Exception>? onError = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _onError = onError;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => _inner.CanExecuteChanged += value;
        remove => _inner.CanExecuteChanged -= value;
    }

    public bool CanExecute(object? parameter)
    {
        try
        {
            return _inner.CanExecute(parameter);
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
            return false;
        }
    }

    public void Execute(object? parameter)
    {
        try
        {
            _inner.Execute(parameter);
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
        }
    }
}
