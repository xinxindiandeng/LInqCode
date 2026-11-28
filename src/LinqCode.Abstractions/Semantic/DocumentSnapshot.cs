using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;

namespace LinqCode.Abstractions.Semantic;

/// <summary>语义查询的输入快照：查询文档 + 编译选项。所有偏移均为用户代码内的字符偏移。</summary>
public sealed record DocumentSnapshot(QueryDocument Document, CompileOptions? Options = null)
{
    public CompileOptions EffectiveOptions => Options ?? new CompileOptions();

    public static DocumentSnapshot FromCode(string code, CompileOptions? options = null) =>
        new(QueryDocument.Parse(code), options);
}
