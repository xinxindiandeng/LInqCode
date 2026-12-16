using System.Globalization;
using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

/// <summary>
/// 检查页签：编译产物的类型/方法列表 + C# 伪代码 / IL / 原生反汇编三栏。
/// </summary>
/// <remarks>
/// 与 WPF 版一致，三栏把<b>所有方法</b>连续排下来，每个方法前插一条标题行——
/// 只在「方法下拉」里选一个的话，入口方法 <c>Main</c> 很容易被漏掉。
/// 三栏同步选中仍是这一页的核心体验：点 IL 里的 <c>call</c>，左边 C# 伪代码要跳到对应行，
/// 右边原生反汇编要跳到同一条指令。同步按「方法序号 + IL 偏移」匹配，不同方法里相同的
/// <c>IL_0000</c> 不会互相串。所以这套逻辑放在模型里、可以单测，界面只绑三个
/// <c>SelectedIndex</c>。
/// <para>
/// 原生反汇编要经 <c>LinqCode.Host.exe --inspect</c> 走进程间，拿不到时只写提示（不抛）：
/// 新前端还没随宿主一起发布，这条链路本来就是「有就用，没有也能看 IL」。
/// </para>
/// </remarks>
public sealed partial class InspectionModel : ObservableObject
{
    private readonly IQueryInspectionService? _service;
    private QueryInspection? _inspection;
    private NativeInspectionResult? _native;
    private string? _loadedPath;

    private IReadOnlyList<InspectedMethod> _methods = [];
    private IReadOnlyList<DeclarationLine> _csharpLines = [];
    private IReadOnlyList<DeclarationLine> _ilLines = [];
    private IReadOnlyList<DeclarationLine> _nativeLines = [];
    private int _selectedCSharpIndex = -1;
    private int _selectedIlIndex = -1;
    private int _selectedNativeIndex = -1;
    private int _selectedMethodIndex = -1;
    private int? _selectedIlOffset;
    private bool _isLoading;
    private bool _isLoadingNative;
    private bool _showCSharp = true;
    private bool _showNative = true;
    private string _statusText = string.Empty;
    private string _nativeNotes = string.Empty;
    private string _nativeEmptyHint = string.Empty;
    private string _emptyHint = string.Empty;

    /// <summary>防回环：一次点击会同时改三个选中项，不加锁就会互相触发。</summary>
    private bool _syncing;

    public InspectionModel(IQueryInspectionService? service = null)
    {
        _service = service;
    }

    /// <summary>
    /// 反编译出的方法。三栏的行集合与它一样都是<b>整体替换</b>而非增量维护——
    /// 增量 <c>Add</c> 会与 <c>ItemsControl</c> 的容器生成撞车（见 <see cref="SyntaxTableModel.Rows"/> 的注释）。
    /// </summary>
    public IReadOnlyList<InspectedMethod> Methods => _methods;

    public IReadOnlyList<DeclarationLine> CSharpLines => _csharpLines;

    public IReadOnlyList<DeclarationLine> IlLines => _ilLines;

    public IReadOnlyList<DeclarationLine> NativeLines => _nativeLines;

    public string CSharpCountText => ArcLocalizationHub.Current?.Format(
        "Results.Inspection.CSharpCount",
        CountCode(_csharpLines).ToString(CultureInfo.InvariantCulture))
        ?? $"C# 伪代码 · {CountCode(_csharpLines)} 行";

    public string IlCountText => ArcLocalizationHub.Current?.Format(
        "Results.Inspection.IlCount",
        CountCode(_ilLines).ToString(CultureInfo.InvariantCulture))
        ?? $"IL · {CountCode(_ilLines)} 行";

    public string NativeCountText => ArcLocalizationHub.Current?.Format(
        "Results.Inspection.NativeCount",
        CountCode(_nativeLines).ToString(CultureInfo.InvariantCulture))
        ?? $"原生反汇编 · {CountCode(_nativeLines)} 条";

    public bool IsCSharpEmpty => CountCode(_csharpLines) == 0;

    public bool IsIlEmpty => CountCode(_ilLines) == 0;

    public bool IsNativeEmpty => CountCode(_nativeLines) == 0;

    /// <summary>
    /// 取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。
    /// </summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    private static int CountCode(IReadOnlyList<DeclarationLine> rows)
    {
        var count = 0;
        foreach (var row in rows)
        {
            if (row.IsCode)
            {
                count++;
            }
        }

        return count;
    }
}
