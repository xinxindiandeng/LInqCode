namespace LinqCode.Core.Queries;

/// <summary>查询种类。v1 支持前四项；VB 形态仅解析保留，不执行。</summary>
public enum QueryKind
{
    Expression,
    Statements,
    Program,
    Sql,
    VbExpression,
    VbStatements,
    VbProgram,
}
