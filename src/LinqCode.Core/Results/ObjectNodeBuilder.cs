using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LinqCode.Core.Limits;

namespace LinqCode.Core.Results;

/// <summary>把任意 .NET 对象转换为中立对象图；处理循环引用、深度与元素上限。</summary>
public sealed partial class ObjectNodeBuilder
{
    // 键弱引用：查询程序集里的类型随 ALC 卸载后，成员元数据不会把类型钉在宿主里。
    private static readonly ConditionalWeakTable<Type, TypeMembers> MemberCache = new();

    private sealed record TypeMembers(PropertyInfo[] Properties, FieldInfo[] Fields);

    public ObjectNode Build(object? value, BuildOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var path = options.DetectCycles ? new HashSet<object>(ReferenceEqualityComparer.Instance) : null;
        var budget = options.MaxNodes;
        var limits = ToLimits(options);
        return BuildCore(value, options, limits, path, depth: 0, ref budget);
    }

    private static ObjectNode BuildCore(
        object? value,
        BuildOptions options,
        ResultLimits limits,
        HashSet<object>? path,
        int depth,
        ref int budget)
    {
        if (budget <= 0)
        {
            var exhausted = ScalarNode.From(value, limits);
            exhausted.IsTruncated = true;
            exhausted.TruncationNote = string.Create(
                CultureInfo.InvariantCulture,
                $"[结果过大，已截断：节点上限 {options.MaxNodes}]");
            return exhausted;
        }

        budget--;

        if (value is null)
        {
            return ScalarNode.From(null, limits);
        }

        var type = value.GetType();

        // 自带 HTML 的内容先于一切判断：它不参与成员展开，也不该被深度上限切成 "[已截断]"
        // ——注意这里在 depth 检查之前返回，否则嵌套在别的对象里的 Highlight 会显示成
        // 一个「已达最大深度」的占位符。
        if (value is IHtmlContent htmlContent)
        {
            return BuildHtml(htmlContent);
        }

        if (value is System.Linq.Expressions.Expression expression)
        {
            return ScalarNode.From(expression.ToString(), limits);
        }

        if (depth == 0 && value is XName or XNamespace)
        {
            return ScalarNode.From(value, limits);
        }

        if (IsScalar(type))
        {
            return ScalarNode.From(value, limits);
        }

        if (depth >= options.MaxDepth)
        {
            var truncated = ScalarNode.From(value, limits);
            truncated.IsTruncated = true;
            truncated.TruncationNote = string.Create(
                CultureInfo.InvariantCulture,
                $"[已达到最大深度 {options.MaxDepth}]");
            return truncated;
        }

        var isReference = !type.IsValueType;
        if (isReference && path is not null && !path.Add(value))
        {
            var circular = new ScalarNode(value, "[循环引用]", type.Name, isNull: false);
            circular.IsCircular = true;
            return circular;
        }

        try
        {
            return BuildComposite(value, type, options, limits, path, depth, ref budget);
        }
        finally
        {
            if (isReference && path is not null)
            {
                path.Remove(value);
            }
        }
    }

    /// <summary>
    /// 渲染一条自带 HTML 的内容；单条失败时降级成一条红色说明，而不是让整个查询失败。
    /// </summary>
    /// <remarks>
    /// 【为什么要兜这一层】控件渲染是用户代码的延伸：<c>new Image("x", 不支持的对象)</c> 会抛
    /// <see cref="ArgumentException"/>，<c>Table</c> 里塞了非法列也会抛。异常一旦冒泡到
    /// <c>QueryExecutor</c>，整个查询被记成 FAILED、结果区已写出的内容全部作废 ——
    /// 用户真正需要看到的是「这一条画不出来 + 原因」，其它结果照常显示。
    /// <para>
    /// 【不吞 OutOfMemoryException】内存耗尽时继续构造 HTML 说明只会让情况更糟。
    /// </para>
    /// </remarks>
    private static HtmlNode BuildHtml(IHtmlContent content)
    {
        try
        {
            return new HtmlNode(content.ToHtml(), content.ToPlainText());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var type = content.GetType().Name;
            var message = ex.Message;
            var html = string.Concat(
                "<div class=\"lp-render-error\" style=\"color:#c00\">",
                System.Net.WebUtility.HtmlEncode(type),
                " 渲染失败：",
                System.Net.WebUtility.HtmlEncode(message),
                "</div>");
            return new HtmlNode(html, $"[{type} 渲染失败：{message}]");
        }
    }
}
