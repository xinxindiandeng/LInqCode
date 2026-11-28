using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Runtime.Semantic;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// Ctrl+Space 的上下文补全：按"光标处期望的类型"把候选重排。
/// </summary>
/// <remarks>
/// 【两种模式必须一起测】只断言 Context 模式"对的排前面"是不够的——
/// 如果 Auto 也被改了顺序，用户边打字边看到列表跳动，那是倒退。
/// 所以每个用例都拿 Auto 的同一位置结果做对照。
/// </remarks>
public sealed class ContextCompletionTests
{
    private static readonly CompileOptions Options = new() { QueryDirectory = Path.GetTempPath() };

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string codeWithCaret, CompletionMode mode)
    {
        var caret = codeWithCaret.IndexOf('|');
        Assert.True(caret >= 0, "测试用例必须用 | 标出插入符");
        var snapshot = DocumentSnapshot.FromCode(codeWithCaret.Remove(caret, 1), Options);
        return await new RoslynSemanticService().GetCompletionsAsync(snapshot, caret, CancellationToken.None, mode);
    }

    /// <summary>某个候选在列表里的位置；不存在返回 int.MaxValue（让"应该更靠前"的断言直接失败）。</summary>
    private static int IndexOf(IReadOnlyList<CompletionItem> items, string name)
    {
        for (var index = 0; index < items.Count; index++)
        {
            if (string.Equals(items[index].DisplayText, name, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return int.MaxValue;
    }

    [Fact]
    public async Task DeclarationTypeBoostsMatchingLocal()
    {
        const string code = "var text = \"abc\";\nvar number = 1;\nint count = |";

        var auto = await CompleteAsync(code, CompletionMode.Auto);
        var context = await CompleteAsync(code, CompletionMode.Context);

        // 没有期望类型时按"局部变量优先 + 名字短优先"，text 在 number 之前。
        Assert.True(IndexOf(auto, "text") < IndexOf(auto, "number"), "自动模式下 text 应排在 number 之前");
        // 目标类型是 int：number 被提到 text 之前。
        Assert.True(IndexOf(context, "number") < IndexOf(context, "text"), "期望 int 时 number 应排在 text 之前");
    }

    [Fact]
    public async Task VarDeclarationHasNoExpectedType()
    {
        const string code = "var text = \"abc\";\nvar number = 1;\nvar count = |";

        var auto = await CompleteAsync(code, CompletionMode.Auto);
        var context = await CompleteAsync(code, CompletionMode.Context);

        // `var` 没有表态要什么类型，两种模式顺序必须一致。
        Assert.Equal(auto[0].DisplayText, context[0].DisplayText);
        Assert.Equal(auto.Count, context.Count);
    }

    [Fact]
    public async Task MemberCompletionBoostsExpectedReturnType()
    {
        const string code = "var text = \"abc\";\nstring upper = text.|";

        var auto = await CompleteAsync(code, CompletionMode.Auto);
        var context = await CompleteAsync(code, CompletionMode.Context);

        // 自动模式：属性（SortText=2）排在方法（3）前，返回 int 的 Length 在返回 string 的 Trim 之前。
        Assert.True(IndexOf(auto, "Length") < IndexOf(auto, "Trim"), "自动模式下 Length 应排在 Trim 之前");
        // 显式请求：目标类型是 string，返回 string 的成员被提到 Length 之前。
        Assert.True(IndexOf(context, "Trim") < IndexOf(context, "Length"), "期望 string 时 Trim 应排在 Length 之前");
    }

    [Fact]
    public async Task ArgumentPositionUsesParameterType()
    {
        const string code = "void Use(string value) { }\nvar text = \"a\";\nvar number = 1;\nUse(|)";

        var context = await CompleteAsync(code, CompletionMode.Context);

        Assert.True(IndexOf(context, "text") < IndexOf(context, "number"), "形参类型是 string，text 应排在 number 之前");
    }

    [Fact]
    public async Task ReturnStatementUsesMethodReturnType()
    {
        const string code = "int Make()\n{\n    var text = \"a\";\n    var number = 1;\n    return |\n}";

        var context = await CompleteAsync(code, CompletionMode.Context);

        Assert.True(IndexOf(context, "number") < IndexOf(context, "text"), "返回类型是 int，number 应排在 text 之前");
    }

    [Fact]
    public async Task AssignmentUsesLeftHandType()
    {
        const string code = "var text = \"a\";\nvar number = 1;\nvar target = 0;\ntarget = |";

        var context = await CompleteAsync(code, CompletionMode.Context);

        // target 初始化为 int，赋值右侧的期望类型就是 int。
        Assert.True(IndexOf(context, "number") < IndexOf(context, "text"), "赋值左侧是 int，number 应排在 text 之前");
    }

    [Fact]
    public async Task ContextModeKeepsNonMatchingCandidates()
    {
        const string code = "var text = \"abc\";\nint count = |";

        var auto = await CompleteAsync(code, CompletionMode.Auto);
        var context = await CompleteAsync(code, CompletionMode.Context);

        // 只重排、不过滤：候选数量完全一致，且不匹配的 text 仍然在列表里。
        Assert.Equal(auto.Count, context.Count);
        Assert.Contains(context, item => item.DisplayText == "text");
    }

    /// <summary>
    /// 重载按"返回类型集合里有没有一条兼容"判断，而不是拿代表签名那条定生死。
    /// </summary>
    /// <remarks>
    /// <c>Math.Max</c> 同时有 int / long / double / decimal 等返回类型，合并成一条候选后
    /// 代表签名只留参数最少的那条。若只看它的返回类型，"double 目标"这种再正常不过的写法就会被判成不兼容。
    /// 这里用同一个成员在两个目标类型下的相对位置来锁定行为：double 目标下 Max 被提前，string 目标下不提前。
    /// </remarks>
    [Fact]
    public async Task OverloadWithOneCompatibleReturnTypeCountsAsCompatible()
    {
        var doubleAuto = await CompleteAsync("double value = Math.|", CompletionMode.Auto);
        var doubleContext = await CompleteAsync("double value = Math.|", CompletionMode.Context);
        var stringAuto = await CompleteAsync("string value = Math.|", CompletionMode.Auto);
        var stringContext = await CompleteAsync("string value = Math.|", CompletionMode.Context);

        // 没有目标类型时两种声明的结果应当完全同序（排除"目标类型影响了默认排序"的可能）。
        Assert.Equal(IndexOf(doubleAuto, "Max"), IndexOf(stringAuto, "Max"));

        Assert.True(
            IndexOf(doubleContext, "Max") < IndexOf(stringContext, "Max"),
            "Math.Max 有返回 double 的重载，double 目标下应比 string 目标下更靠前");
    }
}
