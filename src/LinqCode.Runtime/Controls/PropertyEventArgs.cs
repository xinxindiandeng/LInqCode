namespace LINQPad.Controls;

/// <summary>
/// 事件回调带来的属性快照（参考实现的 <c>PropertyEventArgs</c>）。
/// </summary>
/// <remarks>
/// 参考实现里 <c>HtmlElement.AddEventListener(name, eventProperties, handler)</c> 会在事件触发时
/// 把 JS 事件对象上指定的几个属性抓回来，装进 <see cref="Properties"/>。
/// 本批没有 JS 桥，这个类型只作为 API 形状存在，不会被实例化。
/// </remarks>
public sealed class PropertyEventArgs : EventArgs
{
    /// <summary>事件对象上的属性快照（键是 JS 侧属性名）。</summary>
    public IDictionary<string, string>? Properties { get; set; }
}
