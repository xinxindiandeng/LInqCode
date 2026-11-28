namespace LinqCode.Core.Settings;

/// <summary>
/// 设置项与「某个前端真正存值的地方」之间的桥。两个前端各实现一份，
/// 弹窗只认这个接口，因此同一套目录与编辑逻辑可以跑在两个界面上。
/// </summary>
/// <remarks>
/// <see cref="IsSupported"/> 是「这个前端有没有这项」的唯一判据：
/// 目录里列了但前端没有对应字段的条目不会出现在界面上，避免出现改了没反应的开关。
/// </remarks>
public interface ISettingsBinder
{
    /// <summary>当前前端是否支持该 key。</summary>
    bool IsSupported(string key);

    /// <summary>读当前值；不支持或未设置时返回 null，由 <see cref="SettingItem.Coerce"/> 兜底。</summary>
    object? Read(string key);

    /// <summary>写值。只改内存草稿，落盘时机由调用方决定。</summary>
    void Write(string key, object? value);
}
