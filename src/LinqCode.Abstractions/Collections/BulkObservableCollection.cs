using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace LinqCode.Abstractions.Collections;

/// <summary>
/// 可一次性整体替换内容的 <see cref="ObservableCollection{T}"/>。
/// </summary>
/// <remarks>
/// 直接 <c>Clear()</c> 再逐条 <c>Add()</c> 会先发一次 Reset、再连发 N 个 Add：
/// 绑定了 <c>ItemsControl</c>/<c>TreeView</c> 的控件在 Reset 后可能同步重建容器，
/// 期间的 Add 就落在枚举中 → <see cref="InvalidOperationException"/>（集合已修改）。
/// 语法页签曾经因为同型写法整页崩掉，所以这里把「攒好后一次换掉」做成显式能力：
/// 只发一次 Reset，并在通知期间用 <see cref="ObservableCollection{T}.BlockReentrancy"/> 挡住重入修改。
/// </remarks>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public BulkObservableCollection()
    {
    }

    public BulkObservableCollection(IEnumerable<T> items)
        : base(new List<T>(items ?? throw new ArgumentNullException(nameof(items))))
    {
    }

    /// <summary>
    /// 用 <paramref name="items"/> 的快照整体替换内容，只发一次 Reset 通知。
    /// </summary>
    /// <remarks>
    /// 先把传入序列固化：调用方常常是「就地遍历现有元素再造新序列」，
    /// 边遍历边改会直接在调用方抛异常。
    /// </remarks>
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        IReadOnlyList<T> snapshot = items as IReadOnlyList<T> ?? new List<T>(items);

        using (BlockReentrancy())
        {
            Items.Clear();
            for (var index = 0; index < snapshot.Count; index++)
            {
                Items.Add(snapshot[index]);
            }

            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }

    /// <summary>清空，只发一次 Reset（<see cref="ObservableCollection{T}.Clear"/> 本身也只发一次，这里为对称与可读性保留）。</summary>
    public void ClearAll() => ReplaceAll([]);
}
