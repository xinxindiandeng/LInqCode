using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LinqCode.Arc.Services.Mvvm;

/// <summary>
/// 最小 <see cref="INotifyPropertyChanged"/> 实现。
/// </summary>
/// <remarks>
/// 不引 MVVM 框架：这一层只被两个前端（Avalonia / WPF）与测试共享，
/// 多一个第三方依赖就多一条升级线；绑定需要的能力只有「通知」。
/// <c>INotifyPropertyChanged</c> 在 BCL 里，因此这一层仍然不碰任何界面库。
/// </remarks>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => GetType().Name;

    /// <summary>赋值并在值变化时发通知；返回是否真的变了，调用方据此决定是否继续派生计算。</summary>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        RaisePropertyChanged(propertyName);
        return true;
    }

    protected void RaisePropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
