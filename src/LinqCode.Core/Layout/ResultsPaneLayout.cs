namespace LinqCode.Core.Layout;

/// <summary>
/// 结果面板的分屏方式。两端（WPF / Avalonia）共用这一套语义，界面只负责把枚举翻成行列。
/// <para>
/// 【命名取向】取的是「分割线的方向」，不是「排布的方向」——这是 VS Code、LINQPad 等
/// 编辑器的通行口径，也是容易踩反的地方：
/// <list type="bullet">
/// <item><see cref="SplitVertical"/>：分割线竖直 → 两块**左右**并排。</item>
/// <item><see cref="SplitHorizontal"/>：分割线水平 → 两块**上下**摞起。</item>
/// </list>
/// 中文菜单照参考真值写作「垂直拆分结果面板 / 水平拆分结果面板」，与这里的含义一致。
/// </para>
/// </summary>
public enum ResultsPaneLayout
{
    /// <summary>不分屏：只有一块结果面板。</summary>
    Single = 0,

    /// <summary>左右分屏：分割线竖直，左块为主动面板、右块为副面板。</summary>
    SplitVertical = 1,

    /// <summary>上下分屏：分割线水平，上块为主动面板、下块为副面板。</summary>
    SplitHorizontal = 2,
}

/// <summary>布局枚举上的判定与互转。放在内核，避免两端各写一份 <c>!= Single</c>。</summary>
public static class ResultsPaneLayouts
{
    /// <summary>是否处于分屏状态（任一种方向）。</summary>
    public static bool IsSplit(this ResultsPaneLayout layout) => layout != ResultsPaneLayout.Single;

    /// <summary>分割线是否竖直（此时两块左右并排，需要列定义而不是行定义）。</summary>
    public static bool IsVertical(this ResultsPaneLayout layout) =>
        layout == ResultsPaneLayout.SplitVertical;

    /// <summary>
    /// 再次点同一条菜单时收敛回单面板，点另一条时换成那个方向。
    /// <para>这样两个菜单项既是「切换成这个方向」又是「取消这个方向」，不必再单设一条「取消分屏」。</para>
    /// </summary>
    public static ResultsPaneLayout Toggle(this ResultsPaneLayout current, ResultsPaneLayout target) =>
        current == target ? ResultsPaneLayout.Single : target;
}
