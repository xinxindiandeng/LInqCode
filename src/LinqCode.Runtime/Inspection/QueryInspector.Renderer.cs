using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata.Ecma335;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.OutputVisitor;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Metadata;
using LinqCode.Abstractions.Inspection;
using LinqCode.Runtime.Compilation;
using Mono.Cecil;
using Mono.Cecil.Cil;
using EntityHandle = System.Reflection.Metadata.EntityHandle;
using MethodDefinitionHandle = System.Reflection.Metadata.MethodDefinitionHandle;

namespace LinqCode.Runtime.Inspection;

public static partial class QueryInspector
{
    // 反编译渲染器：ILSpy 的输出访问器定制（格式化选项 + 声明顺序）。
    private static class CSharpRenderer
    {
        public static IReadOnlyList<CSharpLine> Render(
            CSharpDecompiler? decompiler,
            MethodDefinition method,
            IReadOnlyList<IlLine> il)
        {
            if (decompiler is null)
            {
                return [new CSharpLine("   // 无可用反编译器。", null)];
            }

            try
            {
                var handle = MetadataTokens.MethodDefinitionHandle(method.MetadataToken.ToInt32());
                var tree = decompiler.Decompile(new List<EntityHandle> { handle });
                var body = FindBody(tree);
                if (body is null)
                {
                    return [new CSharpLine("   // 该方法没有可显示的语句。", null)];
                }

                var offsets = il.Select(line => line.Offset).ToArray();
                var lines = new List<CSharpLine>();
                var statements = body.Statements.ToList();
                var allStatements = body.Descendants.OfType<Statement>().ToList();
                for (var index = 0; index < statements.Count; index++)
                {
                    var text = statements[index].ToString(Formatting).TrimEnd();
                    var ordinal = allStatements.IndexOf(statements[index]);
                    var statementOffset = MapOffset(ordinal < 0 ? index : ordinal, allStatements.Count, offsets);
                    foreach (var raw in text.Split('\n'))
                    {
                        var line = "   " + raw.TrimEnd('\r');
                        lines.Add(new CSharpLine(line, FindLabelOffset(line) ?? statementOffset));
                    }
                }

                return lines;
            }
            catch (Exception ex) when (ex is DecompilerException or InvalidOperationException
                or ArgumentException or InvalidCastException or NotSupportedException)
            {
                return [new CSharpLine($"   // 无法反编译：{ex.Message}", null)];
            }
        }

        private static BlockStatement? FindBody(AstNode root) => root.Descendants
            .Select(node => node switch
            {
                MethodDeclaration method => method.Body,
                ConstructorDeclaration constructor => constructor.Body,
                DestructorDeclaration destructor => destructor.Body,
                OperatorDeclaration @operator => @operator.Body,
                Accessor accessor => accessor.Body,
                _ => null,
            })
            .FirstOrDefault(body => body is not null);

        private static int? MapOffset(int ordinal, int total, int[] offsets)
        {
            if (offsets.Length == 0)
            {
                return null;
            }

            var index = (int)((long)ordinal * offsets.Length / Math.Max(total, 1));
            return offsets[Math.Clamp(index, 0, offsets.Length - 1)];
        }

        private static int? FindLabelOffset(string text)
        {
            var label = text.AsSpan().Trim();
            return label.Length == 8
                && label.StartsWith("IL_", StringComparison.Ordinal)
                && label[7] == ':'
                && int.TryParse(label[3..7], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var offset)
                    ? offset
                    : null;
        }
    }
}
