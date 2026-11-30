using System.Collections.ObjectModel;

namespace LINQPad.Controls;

/// <summary>
/// 控件集合（参考实现的 <c>ControlCollection&lt;T&gt;</c>）：在 <see cref="Collection{T}"/> 之上
/// 补一个 <see cref="AddRange"/>，并在每次变更前后回调，让宿主有机会把改动同步到画面。
/// </summary>
/// <remarks>
/// 【为什么要回调而不是靠「重新渲染整棵树」】参考实现按控件粒度打补丁：给 <c>table.Rows</c>
/// 加一行，只重画这一行而不是整棵树。回调就是那个补丁点的钩子。
/// <para>
/// 本批是静态渲染（Dump 时一次性出 HTML），回调没有订阅者，但接口先留着：
/// 通道建好后由它驱动增量刷新，届时不用改调用方。
/// </para>
/// <para>
/// 重写的是 <c>InsertItem</c> 这类受保护方法而不是 <c>Add</c>：<c>Add</c> / <c>Insert</c> /
/// <c>Remove</c> / <c>Clear</c> / 索引器赋值全部汇流到这几个方法上，只在一个地方挂钩子才不会漏。
/// </para>
/// </remarks>
public class ControlCollection<T> : Collection<T>
{
    private readonly Action? _onChanging;
    private readonly Action? _onChanged;

    /// <summary>用初始内容与变更回调构造。</summary>
    /// <param name="controls">初始内容。</param>
    /// <param name="onChanging">变更前回调。</param>
    /// <param name="onChanged">变更后回调。</param>
    public ControlCollection(IEnumerable<T> controls, Action? onChanging, Action? onChanged)
        : base(new List<T>(controls ?? throw new ArgumentNullException(nameof(controls))))
    {
        _onChanging = onChanging;
        _onChanged = onChanged;
    }

    /// <summary>空集合（内部构造用：控件自己在构造时建自己的集合，没有回调可挂）。</summary>
    internal ControlCollection()
        : base([])
    {
    }

    /// <summary>用初始内容构造，不挂回调。</summary>
    internal ControlCollection(IEnumerable<T> controls)
        : base(new List<T>(controls ?? throw new ArgumentNullException(nameof(controls))))
    {
    }

    /// <summary>批量追加，只触发一次变更回调。</summary>
    /// <remarks>
    /// 逐个 <c>Add</c> 会让回调触发 N 次，宿主就重画 N 次；批量入口存在的意义就是这一点。
    /// 传自己进来时先复制一份：边遍历边追加会抛「集合已修改」。
    /// </remarks>
    public void AddRange(IEnumerable<T> controls)
    {
        ArgumentNullException.ThrowIfNull(controls);

        IReadOnlyList<T> incoming = ReferenceEquals(controls, this) ? [.. this] : [.. controls];
        if (incoming.Count == 0)
        {
            return;
        }

        _onChanging?.Invoke();
        foreach (var control in incoming)
        {
            Items.Add(control);
        }

        _onChanged?.Invoke();
    }

    /// <inheritdoc />
    protected override void InsertItem(int index, T item)
    {
        _onChanging?.Invoke();
        base.InsertItem(index, item);
        _onChanged?.Invoke();
    }

    /// <inheritdoc />
    protected override void SetItem(int index, T item)
    {
        _onChanging?.Invoke();
        base.SetItem(index, item);
        _onChanged?.Invoke();
    }

    /// <inheritdoc />
    protected override void RemoveItem(int index)
    {
        _onChanging?.Invoke();
        base.RemoveItem(index);
        _onChanged?.Invoke();
    }

    /// <inheritdoc />
    protected override void ClearItems()
    {
        _onChanging?.Invoke();
        base.ClearItems();
        _onChanged?.Invoke();
    }
}

/// <summary>元素类型固定为 <see cref="Control"/> 的控件集合（<c>Span.Children</c> / <c>Div.Children</c> 用它）。</summary>
public class ControlCollection : ControlCollection<Control>
{
    /// <summary>用初始内容与变更回调构造。</summary>
    public ControlCollection(IEnumerable<Control> controls, Action? onChanging, Action? onChanged)
        : base(controls, onChanging, onChanged)
    {
    }

    /// <summary>用初始内容构造，不挂回调。</summary>
    internal ControlCollection(IEnumerable<Control> controls)
        : base(controls)
    {
    }
}
