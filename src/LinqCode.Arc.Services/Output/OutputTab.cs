using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

/// <summary>
/// 输出区的页签。顺序即显示顺序，与 WPF 版一致（结果 / 表达式 / SQL / 检查 / 语法 / 调试 / AI）。
/// </summary>
public enum OutputTab
{
    Results,
    Expression,
    Sql,
    Inspection,
    Syntax,
    Debug,
    Ai,
}

/// <summary>
/// 一个页签的显示状态：标题 + 是否选中 + 点它的命令。
/// </summary>
/// <remarks>
/// 页签做成数据而不是一个写死在 XAML 里的 <c>ToggleButton</c>：界面按集合生成，
/// 增删页签不用动 XAML；「点自己切过去」也挂在元素自己身上，省掉从 <c>e.Source</c> 往上找 DataContext 的代码。
/// </remarks>
public sealed class OutputTabItem : ObservableObject
{
    private bool _isSelected;

    internal OutputTabItem(OutputTab tab, string title, Action<OutputTab> onSelect)
    {
        Tab = tab;
        Title = title;
        SelectCommand = new RelayCommand(() => onSelect(tab));
    }

    public OutputTab Tab { get; }

    public string Title { get; }

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    public RelayCommand SelectCommand { get; }
}
