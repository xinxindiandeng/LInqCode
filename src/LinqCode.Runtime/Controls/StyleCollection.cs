using System.Collections;
using System.Text;

namespace LINQPad.Controls.Core;

/// <summary>一组 CSS 属性（参考实现的 <c>IStyleCollection</c>）：<c>styles["color"] = "red"</c>。</summary>
/// <remarks>
/// 之所以先有接口再有实现：<c>Control.Styles</c> 只暴露读写的三个方法，
/// 渲染要用的 <c>ToCss</c> 不该出现在脚本可见的面上。
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "类型名来自参考实现的公开 API，改名会让按名引用的旧脚本编译不过。")]
public interface IStyleCollection
{
    /// <summary>取或设一条 CSS 属性；取不到时返回 <see langword="null"/>。</summary>
    /// <param name="style">属性名（如 <c>color</c>）。</param>
    string? this[string style] { get; set; }

    /// <summary>设置一条 CSS 属性，等价于 <c>this[style] = value</c>。</summary>
    void Add(string style, string value);

    /// <summary>移除一条 CSS 属性；不存在时什么都不做。</summary>
    void Remove(string style);
}

/// <summary>
/// 有序的 CSS 属性表。渲染时拼成内联 <c>style="…"</c>。
/// </summary>
/// <remarks>
/// 【为什么用 List 而不是 Dictionary】输出要稳定：同一段脚本跑两次，结果 HTML 必须逐字节相同
/// （截图与 diff 门禁都靠这一点）。<see cref="Dictionary{TKey,TValue}"/> 的枚举顺序在 .NET 上
/// 虽然是插入序，但那是实现细节，不写进契约。属性数量个位数，线性查找的代价可以忽略。
/// </remarks>
public sealed class StyleCollection : IStyleCollection, IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _entries = [];

    /// <summary>属性条数。</summary>
    public int Count => _entries.Count;

    /// <inheritdoc />
    public string? this[string style]
    {
        get => Find(style) is { } index ? _entries[index].Value : null;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(style);

            // 空值等价于移除：`width:;` 是无效声明，浏览器会整条丢掉，
            // 但结果 HTML 里留着一截「设过又清空」的痕迹，导出后更难解释。
            if (string.IsNullOrWhiteSpace(value))
            {
                Remove(style);
                return;
            }

            var index = Find(style);
            if (index is { } found)
            {
                _entries[found] = new KeyValuePair<string, string>(_entries[found].Key, value);
                return;
            }

            _entries.Add(new KeyValuePair<string, string>(style, value));
        }
    }

    /// <inheritdoc />
    public void Add(string style, string value) => this[style] = value;

    /// <inheritdoc />
    public void Remove(string style)
    {
        if (Find(style) is { } index)
        {
            _entries.RemoveAt(index);
        }
    }

    /// <summary>
    /// 把本表的属性并到另一张表上，已有的键不覆盖。
    /// </summary>
    /// <remarks>
    /// 表格的「单元格样式」是这么下发的：<c>Table.CellStyles</c> 逐个并到每个单元格上。
    /// 不覆盖已有键，是为了让「单元格自己设过的值」赢过「表格统一设的值」——
    /// 反过来会让 <c>cell.Styles["text-align"] = "right"</c> 在被加进表格后失效。
    /// </remarks>
    internal void ApplyTo(IStyleCollection target)
    {
        foreach (var entry in _entries)
        {
            if (target[entry.Key] is null)
            {
                target[entry.Key] = entry.Value;
            }
        }
    }

    /// <summary>拼成 <c>color:red;font-weight:bold;</c>；空表返回空串。</summary>
    public string ToCss()
    {
        if (_entries.Count == 0)
        {
            return string.Empty;
        }

        var css = new StringBuilder(_entries.Count * 16);
        foreach (var entry in _entries)
        {
            css.Append(entry.Key).Append(':').Append(entry.Value).Append(';');
        }

        return css.ToString();
    }

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _entries.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>按属性名找下标；CSS 属性名大小写不敏感，与浏览器一致。</summary>
    private int? Find(string style)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            if (string.Equals(_entries[i].Key, style, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return null;
    }
}

/// <summary>
/// 按选择器分组的一组样式表（参考实现的 <c>StyleRuleSetCollection</c>，<c>Control.CssChildRules</c> 用它）。
/// </summary>
/// <remarks>
/// <c>rules[".price"] = "color:red"</c> 等价于 <c>.price { color:red }</c>；
/// 渲染时整体加上宿主控件的前缀，所以规则只作用于该控件的后代。
/// </remarks>
public sealed class StyleRuleSetCollection : IEnumerable<KeyValuePair<string, StyleCollection>>
{
    private readonly List<KeyValuePair<string, StyleCollection>> _rules = [];

    /// <summary>规则条数。</summary>
    public int Count => _rules.Count;

    /// <summary>取某个选择器下的样式表；不存在时建一个空的（与参考实现一致，便于链式赋值）。</summary>
    /// <param name="selector">CSS 选择器。</param>
    public StyleCollection this[string selector]
    {
        get
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(selector);
            foreach (var rule in _rules)
            {
                if (string.Equals(rule.Key, selector, StringComparison.Ordinal))
                {
                    return rule.Value;
                }
            }

            var created = new StyleCollection();
            _rules.Add(new KeyValuePair<string, StyleCollection>(selector, created));
            return created;
        }
    }

    /// <summary>读写某个选择器下的某条属性。</summary>
    /// <param name="selector">CSS 选择器。</param>
    /// <param name="style">属性名。</param>
    public string? this[string selector, string style]
    {
        get => this[selector][style];
        set => this[selector][style] = value;
    }

    /// <summary>拼成 <c>前缀 选择器 { 属性 }</c> 序列。</summary>
    /// <param name="selectorPrefix">每条规则前的前缀（通常是 <c>#id </c>）。</param>
    public string ToCss(string selectorPrefix)
    {
        if (_rules.Count == 0)
        {
            return string.Empty;
        }

        var css = new StringBuilder(_rules.Count * 48);
        foreach (var rule in _rules)
        {
            var body = rule.Value.ToCss();
            if (body.Length == 0)
            {
                continue;
            }

            css.Append(selectorPrefix)
               .Append(rule.Key)
               .Append('{')
               .Append(body)
               .Append('}');
        }

        return css.ToString();
    }

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, StyleCollection>> GetEnumerator() => _rules.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
