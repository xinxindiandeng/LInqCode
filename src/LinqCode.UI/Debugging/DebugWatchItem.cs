using LinqCode.Abstractions.Debugging;
using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Debugging;

/// <summary>
/// 监视窗口里的一行：用户输入的表达式 + 最近一次求值结果。
/// <para>
/// 【为什么值可变而表达式不可变】表达式是这一行的身份（去重、删除都按它来），
/// 每次暂停只刷新值；改表达式等于换一条监视，走「删除 + 新增」而不是原地改。
/// </para>
/// <para>
/// 【为什么 IsError 单独一层】错误文本与正常值在界面上要区分（红色 / 常规色），
/// 而 <see cref="Value"/> 保持纯文本，方便复制到别处。
/// </para>
/// </summary>
public sealed class DebugWatchItem : ObservableObject
{
    private string _value = "—";
    private string? _type;
    private bool _isError;

    public DebugWatchItem(string expression)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        Expression = expression.Trim();
    }

    public string Expression { get; }

    /// <summary>最近一次求值的结果文本；未求值（继续运行中）时是「—」。</summary>
    public string Value
    {
        get => _value;
        private set => SetProperty(ref _value, value);
    }

    /// <summary>适配器给的类型名，可能为空（表达式返回 void / 求值失败）。</summary>
    public string? Type
    {
        get => _type;
        private set
        {
            if (SetProperty(ref _type, value))
            {
                OnPropertyChanged(nameof(HasType));
            }
        }
    }

    public bool HasType => !string.IsNullOrEmpty(Type);

    public bool IsError
    {
        get => _isError;
        private set => SetProperty(ref _isError, value);
    }

    /// <summary>用一次求值结果刷新本行；<c>null</c> 表示会话已不在暂停点，回到占位符。</summary>
    public void Apply(DebugEvaluation? evaluation)
    {
        if (evaluation is null)
        {
            Value = "—";
            Type = null;
            IsError = false;
            return;
        }

        Value = evaluation.Value;
        Type = evaluation.IsError ? null : evaluation.Type;
        IsError = evaluation.IsError;
    }
}
