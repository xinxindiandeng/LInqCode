using LinqCode.Debugger.Dap;
using Xunit;

namespace LinqCode.Debugger.Tests;

/// <summary>
/// 异常说明的整形规则。用例里的输入都是 netcoredbg 真实返回的形状（见
/// <c>RealAdapterStopsOnThrownException</c> 的实测输出）。
/// </summary>
public sealed class DapExceptionTextTests
{
    [Fact]
    public void RealAdapterShapeBecomesTypeAndMessage()
    {
        // 实测：exceptionId 带 CLR/ 前缀，description 是「在哪个程序集里抛的 + 消息」的套话。
        var text = DapExceptionText.Compose(
            "CLR/System.DivideByZeroException",
            "Exception thrown: 'System.DivideByZeroException' in LpQuery_8b3fc74caa7a830e.dll: 'Attempted to divide by zero.'");

        Assert.Equal("System.DivideByZeroException: Attempted to divide by zero.", text);
    }

    [Fact]
    public void ChineseMessageSurvivesUnchanged()
    {
        var text = DapExceptionText.Compose(
            "CLR/System.ArgumentNullException",
            "Exception thrown: 'System.ArgumentNullException' in LpQuery_1.dll: '值不能为 null。(Parameter 'x')'");

        Assert.Equal("System.ArgumentNullException: 值不能为 null。(Parameter 'x')", text);
    }

    [Fact]
    public void MessageIsSplitAfterTheAssemblyMarkerNotAtTheLastQuote()
    {
        // 消息里自带 ": '" 时，按最后一处分隔会把消息腰斩成 "x' is null"。
        var text = DapExceptionText.Compose(
            "CLR/System.InvalidOperationException",
            "Exception thrown: 'System.InvalidOperationException' in a.dll: 'bad state: 'x' is null'");

        Assert.Equal("System.InvalidOperationException: bad state: 'x' is null", text);
    }

    [Fact]
    public void MissingExceptionIdKeepsOnlyTheMessage()
    {
        var text = DapExceptionText.Compose(
            null,
            "Exception thrown: 'X' in a.dll: 'boom'");

        Assert.Equal("boom", text);
    }

    [Fact]
    public void MissingDescriptionKeepsOnlyTheType()
    {
        Assert.Equal("System.NullReferenceException", DapExceptionText.Compose("CLR/System.NullReferenceException", null));
    }

    [Fact]
    public void BothMissingYieldsNull()
    {
        Assert.Null(DapExceptionText.Compose(null, null));
        Assert.Null(DapExceptionText.Compose("  ", "  "));
    }

    [Fact]
    public void UnparsableDescriptionIsPrefixedWithoutRepeatingTheType()
    {
        // 抠不出消息时不能丢掉原文：拼一句「类型：原文」，但原文已含类型就不重复。
        Assert.Equal(
            "System.Exception: something odd happened",
            DapExceptionText.Compose("CLR/System.Exception", "something odd happened"));

        Assert.Equal(
            "System.Exception raised in module",
            DapExceptionText.Compose("CLR/System.Exception", "System.Exception raised in module"));
    }

    [Fact]
    public void NativePrefixIsTrimmed()
    {
        Assert.Equal("AccessViolation", DapExceptionText.Compose("Native/AccessViolation", null));
    }
}
