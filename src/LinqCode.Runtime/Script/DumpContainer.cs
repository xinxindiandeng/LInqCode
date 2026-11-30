using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;

namespace LINQPad;

/// <summary>
/// 可变结果面板（参考实现的 <c>DumpContainer</c>）：先 Dump 出一个位置，
/// 之后改 <see cref="Content"/> 就刷新那一块，而不是又追加一条。
/// </summary>
/// <remarks>
/// 【怎么做到「原地更新」】每次刷新都发一个新的结果块，但带着同一个槽位标识；
/// 两端渲染时按槽位只留最后一块。为什么不发「更新指令」：结果流是单向通道，
/// 块一旦发出就没有回执，也没有「改第 N 块」的消息类型 —— 加一种消息要同时改
/// 宿主 RPC、两端渲染与测试，而槽位只是给已有字段加个标记。
/// <para>
/// 【没 Dump 过就改内容不报错】此时还没有面板，参考实现的语义也是静默 ——
/// 脚本里常见「先构造容器、算完再 Dump」，中间赋值不该产生输出。
/// </para>
/// <para>
/// 线程安全：内容可能在后台线程被改（回调里更新进度之类的场景），
/// 这里用锁保护内容与状态，输出本身交给 <see cref="ResultsWriter"/> 的通道。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var panel = new DumpContainer("准备中…");
/// panel.Dump("进度");
/// panel.Content = "完成";
/// </code>
/// </example>
public class DumpContainer : IHtmlContent
{
    private static long _counter;

    private readonly object _gate = new();
    private readonly string _slot = "dc-" + Interlocked.Increment(ref _counter).ToString(CultureInfo.InvariantCulture);
    private readonly List<object?> _appended = [];
    private object? _content;
    private string? _title;
    private int _sourceLine;
    private bool _dumped;

    public DumpContainer()
    {
    }

    public DumpContainer(object? content) => _content = content;

    /// <summary>面板内容。赋值即刷新（前提是这个容器已经 Dump 过一次）。</summary>
    public object? Content
    {
        get
        {
            lock (_gate)
            {
                return _content;
            }
        }

        set
        {
            lock (_gate)
            {
                _content = value;
            }

            Refresh();
        }
    }

    /// <summary>把内容追加到已有内容之后，而不是替换（参考实现的 <c>AppendContent</c>）。</summary>
    public void AppendContent(object? appendedContent)
    {
        lock (_gate)
        {
            _appended.Add(appendedContent);
        }

        Refresh();
    }

    /// <summary>清空面板内容，位置保留。</summary>
    public void ClearContent() => Content = null;

    /// <summary>输出面板并记住位置；之后再改内容都刷新这一块。</summary>
    /// <param name="title">面板标题；省略时沿用上一次给的标题。</param>
    public DumpContainer Dump(string? title = null, [CallerLineNumber] int sourceLine = 0)
    {
        lock (_gate)
        {
            _title = title ?? _title;
            _sourceLine = sourceLine > 0 ? sourceLine : _sourceLine;
            _dumped = true;
        }

        Refresh();
        return this;
    }

    /// <summary>按当前内容重发一次；未 Dump 过、或不在查询执行上下文中时什么都不做。</summary>
    public void Refresh()
    {
        object? content;
        object?[] appended;
        string? title;
        int sourceLine;
        lock (_gate)
        {
            if (!_dumped)
            {
                return;
            }

            content = _content;
            appended = _appended.Count == 0 ? [] : [.. _appended];
            title = _title;
            sourceLine = _sourceLine;
        }

        if (ResultsWriter.Current is not { } writer)
        {
            return;
        }

        if (appended.Length == 0)
        {
            writer.WriteObject(content, title, sourceLine: sourceLine > 0 ? sourceLine : null, slot: _slot);
            return;
        }

        // 追加过多段时拼成一个块：它们是同一个面板的组成部分，拆成多块就没法整块替换了。
        var html = new StringBuilder();
        html.Append(ScriptContent.FormatHtml(content));
        foreach (var item in appended)
        {
            html.Append(ScriptContent.FormatHtml(item));
        }

        writer.WriteHtml(html.ToString(), title, sourceLine > 0 ? sourceLine : null, _slot);
    }

    /// <summary>被当成普通值 Dump 时（例如放进匿名对象里），渲染当前的 <see cref="Content"/>。</summary>
    string IHtmlContent.ToHtml() => ScriptContent.FormatHtml(Content);

    string IHtmlContent.ToPlainText() => ScriptContent.FormatText(Content);

    public override string ToString() => ScriptContent.FormatText(Content);
}
