using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

public sealed partial class SyntaxTableModel : ObservableObject
{
// 装载：解析 / 装快照 / 失败兜底。解析可在后台线程，装表必须回界面线程（快照不可变，跨线程传安全）。
    /// <summary>重新解析源码。代码没变时不重复解析（Roslyn 的解析 + 建行不便宜）。</summary>
    public void Load(string code, IQueryInspectionService? service)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            LoadFailed(Loc("Results.Syntax.Empty", "运行查询后可查看语法树。"));
            return;
        }

        if (service is null)
        {
            LoadFailed(Loc("Results.Syntax.Empty", "运行查询后可查看语法树。"));
            return;
        }

        try
        {
            Apply(service.BuildSyntaxTree(code));
        }
#pragma warning disable CA1031 // 破损代码可能让 Roslyn 抛任意异常；语法页只做提示。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LoadFailed(ArcLocalizationHub.Current?.Format("Results.Syntax.Failed", ex.Message)
            ?? $"语法树生成失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 把已经算好的快照装进表格。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="Load"/> 分开是因为解析要在后台线程跑、装表必须回到界面线程：
    /// 快照本身不可变，跨线程传是安全的；但 <see cref="Rows"/>/<see cref="GraphNodes"/> 的通知
    /// 会被控件直接消费（重建列、设 ItemsSource、重绘关系图），在工作线程上做会炸
    /// 「The calling thread cannot access this object」。
    /// </remarks>
    public void Apply(SyntaxTreeSnapshot snapshot)
    {
        _snapshot = snapshot;
        _collapsed.Clear();
        Truncated = snapshot.Truncated;
        Hint = snapshot.IsEmpty ? Loc("Results.Syntax.EmptyNodes", "这段代码没有可显示的语法节点。") : string.Empty;
        ClearSelection();
        RebuildRows();
    }

    /// <summary>生成失败/不可用：清空并把原因写进 <see cref="Hint"/>。</summary>
    public void LoadFailed(string hint)
    {
        _snapshot = null;
        _collapsed.Clear();
        Rows = [];
        GraphNodes = [];
        GraphTitle = string.Empty;
        ClearSelection();
        Truncated = false;
        Hint = hint;
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;
}
