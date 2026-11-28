namespace LinqCode.Core.Results;

/// <summary>结果展示的运行期开关，对应前端「视图」菜单里的两个勾选项。</summary>
/// <remarks>
/// 为什么是静态可变状态而不是 <c>FormatOptions</c> 的字段：执行会话是缓存的，
/// <c>FormatOptions</c> 在启动时快照构造一次，之后换开关拿不到新值。
/// 进程内执行时 <c>ResultsWriter</c> 直接读这份静态；进程隔离时由每次运行新建的
/// RPC 请求把当前值带到宿主，宿主在执行前重新赋值。
/// </remarks>
public static class ResultDisplayOptions
{
    private static volatile bool _toGrid;
    private static volatile bool _generateHeadings;

    /// <summary>Dump 对象时按数据网格渲染：成员名当表头的一行横表，而不是纵向的「名称/值」表。</summary>
    public static bool ToGrid
    {
        get => _toGrid;
        set => _toGrid = value;
    }

    /// <summary>Dump 未指定标题时，用调用表达式的源码文本当标题。</summary>
    public static bool GenerateHeadings
    {
        get => _generateHeadings;
        set => _generateHeadings = value;
    }
}
