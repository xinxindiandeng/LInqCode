using LinqCode.Arc.Services.Results;

namespace LinqCode.Arc.Services.Output;

/// <summary>
/// 结果集选择器里的一项：一次运行产出的第 N 张表格。
/// </summary>
/// <remarks>
/// 一次 <c>Dump</c> 链常常吐出好几张表（每个 <c>Dump()</c> 一张）。
/// 表格页只能显示一张，所以先把它们收集成「结果集」，让用户自己切——WPF 版就是这么做。
/// </remarks>
/// <param name="Title">块标题（<c>Dump("名称")</c> 给的名字）；为空时用「结果 N」。</param>
/// <param name="Grid">这张表本身。</param>
public sealed record ArcResultSet(string Title, GridResult Grid);
