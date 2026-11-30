using System.Text;
using LinqCode.Core.Queries;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

internal static partial class ScriptQueryGenerator
{
    // 函数形状：名字 + 形参个数 + 返回类型，用于隐式入口的重载消歧。
    private readonly record struct FunctionShape(string Name, int ParameterCount, string ReturnType)
    {
        public static FunctionShape From(string name, ParameterListSyntax parameters, TypeSyntax returnType) =>
            new(name, parameters.Parameters.Count, WrapperGenerator.NormalizeReturnType(returnType));
    }
}
