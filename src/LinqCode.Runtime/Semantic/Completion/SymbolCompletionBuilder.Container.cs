using System.Collections.Immutable;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Semantic.Completion;

internal static partial class SymbolCompletionBuilder
{
    // 容器解析：从语法位置反推命名空间/类型，再把与输入前缀同名的类型顶到前面。
    /// <summary>成员访问看左侧表达式/限定名的类型；其余位置没有容器。</summary>
    private static INamespaceOrTypeSymbol? ResolveContainer(
        SemanticModel model,
        CompletionContext context,
        CancellationToken cancellationToken)
    {
        if (context.Owner is not { } owner)
        {
            return null;
        }

        if (owner.Expression is { } expression)
        {
            // 源码残缺时 GetTypeInfo 依然可用：Roslyn 的错误容忍绑定能救回 lambda 形参、查询变量、
            // 匿名投影、foreach/模式变量等场景（见 TypeInferenceCompletionTests），因此不自建推断。
            var typeInfo = model.GetTypeInfo(expression, cancellationToken);
            var type = typeInfo.Type ?? typeInfo.ConvertedType;
            if (type is { TypeKind: not TypeKind.Error } and { SpecialType: not SpecialType.System_Void })
            {
                return type;
            }

            // `System.Cons` 这种限定名会被解析成成员访问，`System` 作为表达式没有类型，
            // 但它的符号是命名空间——退回符号信息才能列出命名空间成员。
            return model.GetSymbolInfo(expression, cancellationToken).Symbol as INamespaceOrTypeSymbol;
        }

        if (owner.Name is { } name)
        {
            var symbol = model.GetSymbolInfo(name, cancellationToken).Symbol;
            return symbol as INamespaceOrTypeSymbol;
        }

        return null;
    }

    /// <summary>
    /// Ctrl+Space 的上下文补全：把"值能直接当目标类型用"的候选提到最前。
    /// </summary>
    /// <remarks>
    /// 【只排序，不过滤】用户可能正想写一个需要转换的表达式（<c>long total = count * 2</c> 里 count 是 int），
    /// 把不兼容的藏起来会让"明明存在的名字"凭空消失，那是最难排查的一类体验问题。
    /// <para>
    /// 【关键取舍】重载按"集合里有没有一条兼容"判断，而不是拿代表签名的那条定生死。
    /// <c>list.Concat</c> 既可能返回 <c>IEnumerable&lt;T&gt;</c> 也可能返回别的——合并成一条后若只留最后合并进来的返回类型，
    /// 换个重载顺序结论就翻转。这里收集全部返回类型：任一兼容就算兼容（展开后用户能看到那条），
    /// 全都不兼容才降权。这才是"对返回类型不兼容的重载降权"，而不是"整条同名候选降权"。
    /// </para>
    /// 三档：<c>0</c> 兼容（提到最前）、<c>1</c> 其余（保持默认位置）。
    /// <para>
    /// 【为什么不下沉】试过给不兼容项 <c>Boost = 2</c> 让它们沉到最后，结果
    /// <c>int count = |</c> 这种位置的候选超过 <see cref="MaxCompletions"/> 上限，
    /// 被下沉的局部变量直接掉出列表——用户发现"明明存在的名字不见了"。
    /// 那已经是过滤而不是排序；所以只做"往上提"，不做"往下压"。
    /// </para>
    /// </remarks>
    private static void BoostMatchingTypes(
        SemanticModel model,
        List<Candidate> candidates,
        int position,
        CancellationToken cancellationToken)
    {
        if (ExpectedTypeAnalyzer.Expected(model, position, cancellationToken) is not { } expected)
        {
            return;
        }

        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            if (candidate.ValueTypes.IsDefaultOrEmpty)
            {
                continue;
            }

            foreach (var valueType in candidate.ValueTypes)
            {
                if (model.Compilation.ClassifyCommonConversion(valueType, expected).IsImplicit)
                {
                    // CompareTo 先比 Boost，因此这里与名字命中的 Rank 互不干扰。
                    candidates[index] = candidate with { Boost = 0 };
                    break;
                }
            }
        }
    }
}
