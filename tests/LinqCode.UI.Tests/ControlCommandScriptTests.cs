using LinqCode.Abstractions.Results;
using LinqCode.UI.Results;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 反向通道的翻译层：语义命令 → JS 片段，脚本回执 → 结果对象。
/// </summary>
/// <remarks>
/// 分两层：字符串形状断言（改片段时立刻指出「哪条命令的拼法变了」），
/// 以及真 node 执行（<see cref="NodeFactAttribute"/>）—— 后者才是语义判据，
/// 上一轮的引号错位就是四条形状断言全绿、真跑一次才暴露的。
/// 真 WebView 的渲染行为仍由 <c>--shot</c> 门禁与手工验收覆盖。
/// </remarks>
public sealed class ControlCommandScriptTests
{
    [Fact]
    public void FocusTargetsTheElementById()
    {
        var script = ControlCommandScript.Build(
            new ControlCommand(ControlCommandKind.Focus, "lpctl-7"));

        Assert.Contains("const id = \"lpctl-7\";", script, StringComparison.Ordinal);
        Assert.Contains("document.getElementById(id)", script, StringComparison.Ordinal);
        Assert.Contains("el.focus()", script, StringComparison.Ordinal);
    }

    [Fact]
    public void EvalPassesTheCodeAsAFunctionArgumentNotAsSource()
    {
        // 代码里有引号和括号：拼进函数体字符串会破坏语法，作为实参传入才安全。
        const string code = "el.value.indexOf(')')";

        var script = ControlCommandScript.Build(
            new ControlCommand(ControlCommandKind.Eval, "lpctl-1", code, NeedResponse: true));

        var codeJson = System.Text.Json.JsonSerializer.Serialize(code);
        Assert.Contains(")(el, args, " + codeJson + ")", script, StringComparison.Ordinal);
        // 旧拼法（code 的字面量嵌进函数体字符串）会留下这个形状：外层引号被当定界符，
        // 生成的是 eval(value) 而不是 eval("value")。留着这条是为了防回退。
        Assert.DoesNotContain("return eval('", script, StringComparison.Ordinal);
    }

    [NodeFact]
    public void EvalReadsElementPropertyInRealEngine()
    {
        // 参考实现里 Eval("value") 相对元素求值。真跑到引擎里才证明 with(el) + eval(code) 生效。
        var output = NodeScript.Run(
            new ControlCommand(ControlCommandKind.Eval, "lpctl-1", "value", NeedResponse: true),
            NodeScript.Element("lpctl-1", "{ value: '初始值' }"));

        var result = ControlCommandScript.Parse(output.Reply);
        Assert.True(result.Ok, result.Error);
        Assert.Equal("初始值", result.Value);
    }

    [NodeFact]
    public void EvalKeepsStringLiteralsIntact()
    {
        // 上一轮的拼装方式会把这一层引号吃掉（生成 eval(a"b)），string 断言看不出来。
        var output = NodeScript.Run(
            new ControlCommand(ControlCommandKind.Eval, "lpctl-1", "'a\"b'", NeedResponse: true),
            NodeScript.Element("lpctl-1", "{ value: '' }"));

        var result = ControlCommandScript.Parse(output.Reply);
        Assert.True(result.Ok, result.Error);
        Assert.Equal("a\"b", result.Value);
    }

    [NodeFact]
    public void EvalReturnsObjectsAsJsonText()
    {
        // Eval 的返回类型是 string：对象只能以 JSON 文本回来，否则脚本拿到 [object Object]。
        var output = NodeScript.Run(
            new ControlCommand(ControlCommandKind.Eval, "lpctl-1", "({ a: 1, b: 'x' })", NeedResponse: true),
            NodeScript.Element("lpctl-1", "{ value: '' }"));

        var result = ControlCommandScript.Parse(output.Reply);
        Assert.True(result.Ok, result.Error);
        Assert.Equal("""{"a":1,"b":"x"}""", result.Value);
    }

    [NodeFact]
    public void EvalOfNullComesBackAsNullNotTheStringNull()
    {
        // null 走 JSON.stringify 会变成字符串 "null"，脚本那边拿到的是
        // "null" 而不是 null —— 判空从此失效，而且很难看出是编码层的问题。
        var output = NodeScript.Run(
            new ControlCommand(ControlCommandKind.Eval, "lpctl-1", "null", NeedResponse: true),
            NodeScript.Element("lpctl-1", "{ value: '' }"));

        var result = ControlCommandScript.Parse(output.Reply);
        Assert.True(result.Ok, result.Error);
        Assert.Null(result.Value);
    }

    [NodeFact]
    public void RunExecutesForSideEffectWithoutReturningAValue()
    {
        // Run 与 Eval 的差别只在「要不要值」：副作用必须发生，回执里 value 必须是 null。
        var output = NodeScript.Run(
            new ControlCommand(ControlCommandKind.Run, "lpctl-1", "counter.value = Number(value) + 1"),
            NodeScript.Element("lpctl-1", "{ value: '41', counter: { value: 0 } }"),
            state: "globalThis.__elements['lpctl-1'].counter.value");

        var result = ControlCommandScript.Parse(output.Reply);
        Assert.True(result.Ok, result.Error);
        Assert.Null(result.Value);
        Assert.Equal("42", output.State);
    }

    [NodeFact]
    public void MissingElementFailsWithAReasonInsteadOfThrowing()
    {
        // 真引擎里 el 为 null 时，命令不能继续执行（TypeError 会掩盖「元素没渲染」这个原因）。
        var output = NodeScript.Run(
            new ControlCommand(ControlCommandKind.Focus, "lpctl-404"),
            NodeScript.Element("lpctl-1", "{ value: '' }"));

        var result = ControlCommandScript.Parse(output.Reply);
        Assert.False(result.Ok);
        Assert.Contains("lpctl-404", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void EvalScopesTheExpressionToTheElement()
    {
        // 参考实现里 Eval("value") 是相对元素求值的，脚本不该被迫写成 el.value。
        var script = ControlCommandScript.Build(
            new ControlCommand(ControlCommandKind.Eval, "lpctl-1", "value", NeedResponse: true));

        Assert.Contains("with (el)", script, StringComparison.Ordinal);
    }

    [Fact]
    public void ArgumentsBecomeALiteralArray()
    {
        var script = ControlCommandScript.Build(new ControlCommand(
            ControlCommandKind.InvokeMethod,
            "lpctl-2",
            Method: "setData",
            Args: ["\"中文\"", "3", "true"]));

        Assert.Contains("const args = [\"中文\", 3, true];", script, StringComparison.Ordinal);
        Assert.Contains("[\"setData\"].apply", script, StringComparison.Ordinal);
    }

    [Fact]
    public void WindowScopedCallsFallBackToWindow()
    {
        var script = ControlCommandScript.Build(new ControlCommand(
            ControlCommandKind.InvokeMethod,
            ControlId: null,
            Method: "lpDebugDump"));

        Assert.Contains("id ? el : window", script, StringComparison.Ordinal);
        Assert.Contains("\"lpDebugDump\"", script, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingElementFailsBeforeRunningTheCommand()
    {
        var script = ControlCommandScript.Build(
            new ControlCommand(ControlCommandKind.Copy, "lpctl-9"));

        // 元素不在页面上时必须先返回失败：继续执行会把 null 传给 el.select 并抛出 TypeError。
        Assert.Contains("if (id && !el)", script, StringComparison.Ordinal);
    }

    [Fact]
    public void SuccessfulReplyCarriesTheValue()
    {
        var result = ControlCommandScript.Parse("""{"ok":true,"value":"abc"}""");

        Assert.True(result.Ok);
        Assert.Equal("abc", result.Value);
    }

    [Fact]
    public void UndefinedValueBecomesNull()
    {
        var result = ControlCommandScript.Parse("""{"ok":true,"value":null}""");

        Assert.True(result.Ok);
        Assert.Null(result.Value);
    }

    [Fact]
    public void ObjectValueBecomesJsonText()
    {
        // Eval 返回 string：对象只能以 JSON 文本回来，否则脚本拿到的是 "[object Object]"。
        var result = ControlCommandScript.Parse("""{"ok":true,"value":{"a":1}}""");

        Assert.True(result.Ok);
        Assert.Equal("""{"a":1}""", result.Value);
    }

    [Fact]
    public void FailedReplyKeepsTheReason()
    {
        var result = ControlCommandScript.Parse("""{"ok":false,"error":"页面上找不到元素 lpctl-3"}""");

        Assert.False(result.Ok);
        Assert.Contains("找不到元素", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void GarbageReplyIsAFailureNotAnException()
    {
        // 导航中途拿到的可能是半截 JSON：调用方在脚本线程上，抛异常会变成一条无关的 RPC 错误。
        var result = ControlCommandScript.Parse("<html>");

        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void EmptyReplyIsAFailure()
    {
        var result = ControlCommandScript.Parse("   ");

        Assert.False(result.Ok);
    }

    [Fact]
    public void HelpersExposeSelectAndCopy()
    {
        Assert.Contains("window.lpSelect", ControlCommandScript.Helpers, StringComparison.Ordinal);
        Assert.Contains("execCommand('copy')", ControlCommandScript.Helpers, StringComparison.Ordinal);
    }
}
