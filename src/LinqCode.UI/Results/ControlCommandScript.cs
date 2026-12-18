using System.Text.Json;
using LinqCode.Abstractions.Results;
using LinqCode.Localization;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

/// <summary>
/// 语义命令 ⇄ JS 的翻译层：把 <see cref="ControlCommand"/> 拼成一段自求值脚本，再把回执解析回结果。
/// </summary>
/// <remarks>
/// 【为什么单独一个类】这段逻辑要在 WebView 上跑，但它本身是纯字符串变换 ——
/// 混在 <see cref="ResultsView"/> 里就只能靠「启动一个真 WebView 点一下」来验证。
/// 抽出来之后，命令形状（把 <c>Focus</c> 拼成 <c>el.focus()</c>）与回执解析都能单测，
/// 留给真机验证的只剩「WebView 认不认这段语法」。
/// <para>
/// 【回执为什么统一包一层】<c>ExecuteScriptAsync</c> 对 <c>undefined</c> 给的是字符串
/// <c>"null"</c>，对对象给的是 JSON —— 调用方分不清「求值结果就是 null」与「脚本没写 return」。
/// 统一返回 <c>{ ok, value, error }</c>，两种失败就分开了。
/// </para>
/// </remarks>
internal static class ControlCommandScript
{
    /// <summary>
    /// 注入两个小工具函数（选区与复制），与控件桥一起装到页面上。
    /// </summary>
    /// <remarks>
    /// 【复制为什么不用 clipboard API】<c>navigator.clipboard.writeText</c> 返回 Promise，
    /// 而 <c>ExecuteScriptAsync</c> 不等 Promise（拿到的是一个空的 <c>{}</c>），
    /// 于是「复制失败」与「复制成功」对调用方完全一样。选区 + <c>execCommand</c> 是同步的，
    /// 返回值就是真实结果。
    /// </remarks>
    public const string Helpers = """
        <script>
        (() => {
          if (window.lpSelect) return;
          window.lpSelect = el => {
            if (el.select) { el.select(); return null; }
            const range = document.createRange();
            range.selectNodeContents(el);
            const selection = window.getSelection();
            selection.removeAllRanges();
            selection.addRange(range);
            return null;
          };
          window.lpCopy = el => {
            window.lpSelect(el);
            return document.execCommand('copy');
          };
        })();
        </script>
        """;
    /// <summary>把一条命令拼成自求值脚本。</summary>
    /// <param name="command">命令内容。</param>
    public static string Build(ControlCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var idJson = JsonSerializer.Serialize(command.ControlId);
        var codeJson = JsonSerializer.Serialize(command.Code ?? string.Empty);
        var methodJson = JsonSerializer.Serialize(command.Method ?? string.Empty);
        var argsJson = command.Args is { Length: > 0 } args ? "[" + string.Join(", ", args) + "]" : "[]";
        var notFoundPrefix = JsonSerializer.Serialize(
            LocalizationHub.Current?["Control.ElementNotFound"] ?? "页面上找不到元素 ");
        var call = BuildCallExpression(command, codeJson, methodJson);

        return $$"""
            (function () {
              // null 必须原样回去：JSON.stringify(null) 得到的是字符串 "null"，
              // 脚本那边 Eval("null") 会拿到字符串而不是 null，与 undefined 的语义也对不上。
              const lpEncode = r => r == null ? null : (typeof r === 'string' ? r : JSON.stringify(r));
              try {
                const id = {{idJson}};
                const el = id ? document.getElementById(id) : null;
                if (id && !el) return { ok: false, error: {{notFoundPrefix}} + id };
                const args = {{argsJson}};
                const r = ({{call}});
                return { ok: true, value: lpEncode(r) };
              } catch (e) {
                return { ok: false, error: String((e && e.message) || e) };
              }
            })()
            """;
    }

    private static string BuildCallExpression(ControlCommand command, string codeJson, string methodJson) =>
        command.Kind switch
        {
            ControlCommandKind.Focus => "el.focus()",
            ControlCommandKind.SelectAll => "lpSelect(el)",
            ControlCommandKind.Copy => "lpCopy(el)",
            // eval 在 with 块内执行：code 里可以直接写 value / innerText 这些元素属性
            // （参考实现的 Eval 就是相对元素求值的），也能用导出给它的 el 与 args 两个变量。
            //
            // 【code 必须走形参，不能拼进函数体字符串】new Function 的函数体本身是一个字符串，
            // 把 code 的字面量拼进去时，外层的 " 会被当成这个字符串的定界符吃掉：实测生成的是
            // eval(value) 而不是 eval("value")，脚本拿到 ReferenceError「value is not defined」。
            // 走形参之后 code 是运行时才求值的字符串，与它内含什么引号、括号无关。
            ControlCommandKind.Eval =>
                "new Function('el', 'args', 'code', 'with (el) { return eval(code) }')(el, args, " + codeJson + ")",
            ControlCommandKind.Run =>
                "new Function('el', 'args', 'code', 'with (el) { eval(code) }')(el, args, " + codeJson + ")",
            // 没有元素 id 表示作用域是 window（EvalMethodOnWindow 那一族）。
            ControlCommandKind.InvokeMethod =>
                $"(id ? el : window)[{methodJson}].apply(id ? el : window, args)",
            _ => "null",
        };

    /// <summary>解析脚本回报的 <c>{ ok, value, error }</c>。</summary>
    /// <param name="raw">脚本返回值（<c>ExecuteScriptAsync</c> 给的 JSON 文本）。</param>
    /// <remarks>
    /// 【对象/数组为什么给 JSON 文本】<c>Eval</c> 的返回类型是 <see cref="string"/>，
    /// 而 JS 里求值出对象是常见写法（返回 <c>window.location</c>）。转成 JSON 至少保留了信息，
    /// 直接 <c>ToString()</c> 只会得到 <c>[object Object]</c>。
    /// </remarks>
    public static ControlCommandResult Parse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return ControlCommandResult.Failed(
                LocalizationHub.Current?["Control.NoContent"] ?? "结果区没有返回任何内容。");
        }

        try
        {
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return ControlCommandResult.Failed(Format("Control.UnexpectedFormat", "结果区返回了非预期的格式：{0}", raw));
            }

            if (!root.TryGetProperty("ok", out var okTag) || okTag.ValueKind != JsonValueKind.True)
            {
                var reason = root.TryGetProperty("error", out var errorTag) && errorTag.ValueKind == JsonValueKind.String
                    ? errorTag.GetString()
                    : raw;
                return ControlCommandResult.Failed(
                    reason ?? LocalizationHub.Current?["Control.ScriptFailed"] ?? "脚本执行失败。");
            }

            if (!root.TryGetProperty("value", out var valueTag))
            {
                return ControlCommandResult.Done();
            }

            return ControlCommandResult.WithValue(valueTag.ValueKind switch
            {
                JsonValueKind.String => valueTag.GetString(),
                JsonValueKind.Null => null,
                JsonValueKind.Undefined => null,
                _ => valueTag.GetRawText(),
            });
        }
        catch (JsonException)
        {
            return ControlCommandResult.Failed(Format("Control.UnparseableContent", "结果区返回的内容无法解析：{0}", raw));
        }
    }

    private static string Format(string key, string fallback, string arg) =>
        LocalizationHub.Current?.Format(key, arg)
            ?? fallback.Replace("{0}", arg, StringComparison.Ordinal);
}
