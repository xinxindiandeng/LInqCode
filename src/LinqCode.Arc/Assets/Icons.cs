using Avalonia.Media;

namespace LinqCode.Arc.Assets;

/// <summary>
/// 界面图标：全部是矢量路径，几何数据与 WPF 版 <c>Themes/Icons.xaml</c> 同源（16×16 viewBox）。
/// </summary>
/// <remarks>
/// 为什么不用字体图标：WPF 那边用的是 Segoe MDL2 Assets，那是 Windows 自带字体，
/// macOS / Linux 上没有，用了就等于把界面锁死在 Windows。
/// <para>
/// 为什么放在 C# 里而不是 XAML 资源字典：Avalonia 的 <c>StreamGeometry</c> 在 XAML 里既不认
/// <c>FillRule</c> 也没有内容属性，写不进资源；<see cref="Geometry.Parse(string)"/> 支持
/// 与 WPF 相同的「F0/F1 填充规则 + 路径」简写，一份字符串两边通用。
/// </para>
/// </remarks>
public static class Icons
{
    public static Geometry Search { get; } = Geometry.Parse(
        "F0 M7,1 A6,6 0 1 0 10.5,11.9 L13.8,15.2 15.2,13.8 11.9,10.5 A6,6 0 0 0 7,1 Z M7,3 A4,4 0 1 1 7,11 A4,4 0 0 1 7,3 Z");

    public static Geometry Add { get; } = Geometry.Parse("M7,1 H9 V7 H15 V9 H9 V15 H7 V9 H1 V7 H7 Z");

    public static Geometry Close { get; } = Geometry.Parse(
        "M3.5,2 L8,6.5 L12.5,2 L14,3.5 L9.5,8 L14,12.5 L12.5,14 L8,9.5 L3.5,14 L2,12.5 L6.5,8 L2,3.5 Z");

    public static Geometry ChevronDown { get; } = Geometry.Parse("M3,5 L8,10 L13,5 L14.4,6.4 L8,12.8 L1.6,6.4 Z");

    public static Geometry ChevronRight { get; } = Geometry.Parse("M5,2 L11,8 L5,14 L3.6,12.6 L8.2,8 L3.6,3.4 Z");

    public static Geometry Folder { get; } = Geometry.Parse(
        "M1,3 A1,1 0 0 1 2,2 H6 L8,4 H14 A1,1 0 0 1 15,5 V13 A1,1 0 0 1 14,14 H2 A1,1 0 0 1 1,13 Z");

    public static Geometry FolderOpen { get; } = Geometry.Parse(
        "M1,3 A1,1 0 0 1 2,2 H6 L8,4 H13 A1,1 0 0 1 14,5 V6 H4 L1,14 V3 Z M5,7 H16 L13,14 H2 Z");

    public static Geometry File { get; } = Geometry.Parse("F0 M3,1 H9 L13,5 V15 H3 Z M9,1 V5 H13 Z");

    public static Geometry NewFile { get; } = Geometry.Parse(
        "F0 M3,1 H9 L13,5 V15 H3 Z M9,1 V5 H13 Z M7,7 H9 V9 H11 V11 H9 V13 H7 V11 H5 V9 H7 Z");

    public static Geometry Database { get; } = Geometry.Parse(
        "F0 M8,1 C4.7,1 2,2.1 2,3.5 V12.5 C2,13.9 4.7,15 8,15 C11.3,15 14,13.9 14,12.5 V3.5 C14,2.1 11.3,1 8,1 Z "
        + "M8,3 C10.5,3 12,3.5 12,4 C12,4.5 10.5,5 8,5 C5.5,5 4,4.5 4,4 C4,3.5 5.5,3 8,3 Z "
        + "M4,6.1 C5.1,6.6 6.5,6.9 8,6.9 C9.5,6.9 10.9,6.6 12,6.1 V8 C12,8.5 10.5,9 8,9 C5.5,9 4,8.5 4,8 Z "
        + "M4,10.1 C5.1,10.6 6.5,10.9 8,10.9 C9.5,10.9 10.9,10.6 12,10.1 V12 C12,12.5 10.5,13 8,13 C5.5,13 4,12.5 4,12 Z");

    public static Geometry Table { get; } = Geometry.Parse(
        "F0 M1,2 H15 V14 H1 Z M3,4 V6 H7 V4 Z M9,4 V6 H13 V4 Z M3,8 V10 H7 V8 Z M9,8 V10 H13 V8 Z");

    public static Geometry Grid { get; } = Geometry.Parse(
        "F0 M1,2 H7 V7 H1 Z M9,2 H15 V7 H9 Z M1,9 H7 V14 H1 Z M9,9 H15 V14 H9 Z");

    public static Geometry Play { get; } = Geometry.Parse("M4,2 L14,8 L4,14 Z");

    public static Geometry Stop { get; } = Geometry.Parse("M3,3 H13 V13 H3 Z");

    /// <summary>暂停：两根竖条（与 <see cref="Play"/> 同 16×16 框，图标切换时基线不跳）。</summary>
    public static Geometry Pause { get; } = Geometry.Parse("M4,3 H7 V13 H4 Z M9,3 H12 V13 H9 Z");

    /// <summary>单步跳过：越过一行（下箭头 + 底线）。</summary>
    public static Geometry StepOver { get; } = Geometry.Parse(
        "M8,2 L12,7 H9.5 V11 H6.5 V7 H4 Z M3,13 H13 V15 H3 Z");

    /// <summary>单步进入：进入方法（下箭头 + 圆点）。</summary>
    public static Geometry StepInto { get; } = Geometry.Parse(
        "M8,1 L12,6 H9.5 V10 H6.5 V6 H4 Z M8,11 A2,2 0 1 1 8,15 A2,2 0 0 1 8,11 Z");

    /// <summary>单步跳出：退出一层（上箭头 + 顶线）。</summary>
    public static Geometry StepOut { get; } = Geometry.Parse(
        "M8,5 L4,10 H6.5 V14 H9.5 V10 H12 Z M3,1 H13 V3 H3 Z");

    /// <summary>断点：实心圆点，与 WPF 的 <c>Icon.Breakpoint</c> 同形。</summary>
    public static Geometry Breakpoint { get; } = Geometry.Parse("M8,2 A6,6 0 1 0 8,14 A6,6 0 0 0 8,2 Z");

    public static Geometry Bug { get; } = Geometry.Parse(
        "F0 M8,2 A2,2 0 0 1 10,4 V4.4 A5,5 0 0 1 13,9 H14 V11 H13 A5,5 0 0 1 3,11 H2 V9 H3 A5,5 0 0 1 6,4.4 V4 A2,2 0 0 1 8,2 Z "
        + "M6,7 V8.5 H10 V7 Z M6,10 V11.5 H10 V10 Z");

    public static Geometry Settings { get; } = Geometry.Parse(
        "M2,3 H14 V5 H2 Z M2,11 H14 V13 H2 Z M5,1 H8 V7 H5 Z M8,9 H11 V15 H8 Z");

    public static Geometry Refresh { get; } = Geometry.Parse(
        "M8,2 V4 A4,4 0 1 0 12,8 H14 A6,6 0 1 1 8,2 Z M8,2 L4,5 H8 Z");

    public static Geometry Trash { get; } = Geometry.Parse("M6,1 H10 L11,2 H14 V4 H2 V2 H5 Z M3,5 H13 L12,15 H4 Z");

    public static Geometry Edit { get; } = Geometry.Parse("M11.5,1.5 L14.5,4.5 L6,13 H3 V10 Z");

    public static Geometry Syntax { get; } = Geometry.Parse(
        "M2,2 H5 V5 H2 Z M2,7 H5 V10 H2 Z M2,12 H5 V15 H2 Z M7,3 H14 V4 H7 Z M7,8 H12 V9 H7 Z M7,13 H10 V14 H7 Z");

    /// <summary>全部展开：一对向外箭头。</summary>
    public static Geometry ExpandAll { get; } = Geometry.Parse("M3,6 L8,1 L13,6 Z M3,10 L8,15 L13,10 Z");

    /// <summary>全部折叠：一对向内箭头。</summary>
    public static Geometry CollapseAll { get; } = Geometry.Parse("M3,2 L8,7 L13,2 Z M3,14 L8,9 L13,14 Z");

    /// <summary>
    /// 放大镜加号。几何取自 WPF 的 <c>Icon.ZoomIn</c>，但补了 <c>F0</c>：
    /// 不写填充规则时外圆是实心的，镜头里的加号与外圆同色，等于白画。
    /// </summary>
    public static Geometry ZoomIn { get; } = Geometry.Parse(
        "F0 M7,1 A6,6 0 1 0 10.5,11.9 L13.8,15.2 15.2,13.8 11.9,10.5 A6,6 0 0 0 7,1 Z M7,3 A4,4 0 1 1 7,11 A4,4 0 0 1 7,3 Z "
        + "M6,4 H8 V6 H10 V8 H8 V10 H6 V8 H4 V6 H6 Z");

    /// <summary>放大镜减号（同 <see cref="ZoomIn"/> 的填充规则处理）。</summary>
    public static Geometry ZoomOut { get; } = Geometry.Parse(
        "F0 M7,1 A6,6 0 1 0 10.5,11.9 L13.8,15.2 15.2,13.8 11.9,10.5 A6,6 0 0 0 7,1 Z M7,3 A4,4 0 1 1 7,11 A4,4 0 0 1 7,3 Z "
        + "M4,6 H10 V8 H4 Z");

    /// <summary>适应窗口：四个角的取景框。</summary>
    public static Geometry Fit { get; } = Geometry.Parse(
        "M2,2 H7 V4 H4 V7 H2 Z M9,2 H14 V7 H12 V4 H9 Z M2,9 H4 V12 H7 V14 H2 Z M12,9 H14 V14 H9 V12 H12 Z");

    public static Geometry Plugin { get; } = Geometry.Parse(
        "M6,1 V4 H4 V7 A4,4 0 0 0 7.2,10.9 V14 H8.8 V10.9 A4,4 0 0 0 12,7 V4 H10 V1 H8.4 V4 H7.6 V1 Z");

    public static Geometry Warning { get; } = Geometry.Parse(
        "F0 M8,1 L15,14 H1 Z M7,6 V9.5 H9 V6 Z M7,11 V12.5 H9 V11 Z");

    public static Geometry Info { get; } = Geometry.Parse(
        "F0 M8,1 A7,7 0 1 0 8,15 A7,7 0 0 0 8,1 Z M7,7 H9 V12 H7 Z M7,4 H9 V6 H7 Z");

    public static Geometry Help { get; } = Geometry.Parse(
        "F0 M8,1 A7,7 0 1 0 8,15 A7,7 0 0 0 8,1 Z M7,5.5 A1,1 0 1 1 8.8,6.2 C8.3,6.9 7.2,7.2 7.2,8.8 H8.8 "
        + "C8.8,7.8 9.8,7.5 10.3,6.7 A2.5,2.5 0 1 0 6.1,5 Z M7,10 H9 V12 H7 Z");

    public static Geometry More { get; } = Geometry.Parse(
        "M3,7 A1.5,1.5 0 1 1 3,10 A1.5,1.5 0 0 1 3,7 Z M8,7 A1.5,1.5 0 1 1 8,10 A1.5,1.5 0 0 1 8,7 Z "
        + "M13,7 A1.5,1.5 0 1 1 13,10 A1.5,1.5 0 0 1 13,7 Z");

    public static Geometry Code { get; } = Geometry.Parse(
        "M5,2 L1,8 L5,14 L6.8,12.8 L3.6,8 L6.8,3.2 Z M11,2 L14.4,3.2 L11.2,8 L14.4,12.8 L11,14 L7.6,8 Z");

    /// <summary>输出区「表达式」页签：一对大括号。</summary>
    public static Geometry Expression { get; } = Geometry.Parse(
        "M6,1 C4.3,1 3.5,1.8 3.5,3.5 V6 C3.5,7.2 3,8 1.8,8 C3,8 3.5,8.8 3.5,10 V12.5 C3.5,14.2 4.3,15 6,15 "
        + "V13.4 C5.4,13.4 5.1,13 5.1,12.3 V10 C5.1,8.7 4.6,8 3.4,8 C4.6,8 5.1,7.3 5.1,6 V3.7 C5.1,3 5.4,2.6 6,2.6 Z "
        + "M10,1 C11.7,1 12.5,1.8 12.5,3.5 V6 C12.5,7.2 13,8 14.2,8 C13,8 12.5,8.8 12.5,10 V12.5 C12.5,14.2 11.7,15 10,15 "
        + "V13.4 C10.6,13.4 10.9,13 10.9,12.3 V10 C10.9,8.7 11.4,8 12.6,8 C11.4,8 10.9,7.3 10.9,6 V3.7 C10.9,3 10.6,2.6 10,2.6 Z");

    /// <summary>输出区「检查」页签：放大镜 + 代码行。</summary>
    public static Geometry Inspect { get; } = Geometry.Parse(
        "F0 M1,1 H10 V2.4 H1 Z M1,4 H7 V5.4 H1 Z M1,7 H5 V8.4 H1 Z M11,7 A4,4 0 1 0 11,15 A4,4 0 0 0 11,7 Z "
        + "M11,8.4 A2.6,2.6 0 1 1 11,13.6 A2.6,2.6 0 0 1 11,8.4 Z");

    /// <summary>「AI」页签：四角星。</summary>
    public static Geometry Ai { get; } = Geometry.Parse(
        "F0 M8,1 L9.6,5.4 L14,7 L9.6,8.6 L8,13 L6.4,8.6 L2,7 L6.4,5.4 Z M12.5,11 L13.2,12.8 L15,13.5 "
        + "L13.2,14.2 L12.5,16 L11.8,14.2 L10,13.5 L11.8,12.8 Z");

    /// <summary>「复制」：两张叠起来的纸。</summary>
    public static Geometry Copy { get; } = Geometry.Parse(
        "F0 M4,1 H11 L14,4 V11 H4 Z M11,2.4 V4.4 H13 Z M2,5 H3.4 V14.6 H10 V16 H2 Z");

    /// <summary>「导出」：托盘 + 向下的箭头。</summary>
    public static Geometry Export { get; } = Geometry.Parse(
        "M7,1 H9 V7 H12 L8,11.5 L4,7 H7 Z M2,13 H14 V15 H2 Z");

    public static Geometry ChevronLeft { get; } = Geometry.Parse("M11,2 L12.4,3.4 L7.8,8 L12.4,12.6 L11,14 L5,8 Z");

    /// <summary>折叠三角（朝下 = 已展开，可收起）。</summary>
    public static Geometry TriangleDown { get; } = Geometry.Parse("M3,5.5 H13 L8,11.5 Z");

    /// <summary>展开三角（朝右 = 已收起，可展开）。</summary>
    public static Geometry TriangleRight { get; } = Geometry.Parse("M5.5,3 L11.5,8 L5.5,13 Z");

    // 窗口按钮：与 WPF 的 Segoe MDL2 字形（E921 / E922 / E8BB）等价的矢量。
    public static Geometry Minimize { get; } = Geometry.Parse("M2,7.5 H12 V9.5 H2 Z");

    public static Geometry Maximize { get; } = Geometry.Parse("M2,3 H12 V13 H2 Z M3.4,4.4 V11.6 H10.6 V4.4 Z");

    public static Geometry Restore { get; } = Geometry.Parse(
        "M4,2 H12 V10 H4 Z M5.4,3.4 V8.6 H10.6 V3.4 Z M2,6 H3.4 V12.6 H10 V14 H2 Z");
}
