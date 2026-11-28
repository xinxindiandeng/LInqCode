using System.Text;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

public sealed class CoreAcceptanceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-core-" + Guid.NewGuid().ToString("N"));

    public CoreAcceptanceTests() => Directory.CreateDirectory(_dir);

    [Theory]
    [InlineData("1 + 1", QueryKind.Expression)]
    [InlineData("var x = 1;\nConsole.WriteLine(x);", QueryKind.Statements)]
    [InlineData("static void Main() { }", QueryKind.Program)]
    [InlineData("select * from People", QueryKind.Sql)]
    [InlineData("WITH cte AS (select 1) select * from cte", QueryKind.Sql)]
    public void DetectorRecognizesQueryShapes(string code, QueryKind expected) =>
        Assert.Equal(expected, QueryKindDetector.Detect(QueryDocument.Parse(code)));

    [Fact]
    public void ExplicitKindWinsOverShape()
    {
        var document = QueryDocument.Parse("<Query Kind=\"Statements\">\n</Query>\n\nselect 1");

        Assert.Equal(QueryKind.Statements, QueryKindDetector.Detect(document));
    }

    [Fact]
    public void TextFilePreservesBomAndLineEndings()
    {
        var path = Path.Combine(_dir, "bom.linq");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("a\r\nb\r\n")]);

        var first = TextFile.Read(path);
        Assert.True(first.Info.HasBom);
        Assert.Equal(LineEnding.CrLf, first.Info.LineEnding);

        TextFile.Write(path, first.Text, first.Info);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Equal(LineEnding.CrLf, TextFile.Read(path).Info.LineEnding);
    }

    [Fact]
    public void CyclicReferenceIsReportedWithoutRecursion()
    {
        var node = new Node();
        node.Next = node;

        var result = new ObjectNodeBuilder().Build(node, new BuildOptions());
        var child = Assert.Single(result.Members);

        Assert.True(child.IsCircular);
        Assert.Equal("[循环引用]", Assert.IsType<ScalarNode>(child).Text);
    }

    [Fact]
    public void DepthLimitMarksTruncatedNode()
    {
        var root = new Node { Next = new Node { Next = new Node() } };

        var result = new ObjectNodeBuilder().Build(root, new BuildOptions { MaxDepth = 2 });

        var levelOne = Assert.Single(result.Members);
        var levelTwo = Assert.Single(levelOne.Members);
        Assert.True(levelTwo.IsTruncated);
        Assert.Contains("最大深度", levelTwo.TruncationNote, StringComparison.Ordinal);
    }

    [Fact]
    public void StringLimitAppliesToNestedMembers()
    {
        var result = new ObjectNodeBuilder().Build(
            new { Nested = new { Text = new string('x', 20) } },
            new BuildOptions { MaxStringLength = 5 });

        var text = Text(Member(result, "Nested"), "Text");

        Assert.StartsWith("xxxxx", text, StringComparison.Ordinal);
        Assert.NotEqual(new string('x', 20), text);
    }

    [Fact]
    public void ElementLimitMarksListAndKeepsTotalCount()
    {
        var result = new ObjectNodeBuilder().Build(
            Enumerable.Range(1, 10).ToArray(),
            new BuildOptions { MaxElements = 3 });

        var list = Assert.IsType<ListNode>(result);
        Assert.Equal(3, list.Items.Count);
        Assert.Equal(10, list.TotalCount);
        Assert.True(list.IsTruncated);
        Assert.Contains("共 10 项", list.TruncationNote, StringComparison.Ordinal);
    }

    [Fact]
    public void ScalarTypesAndEmptyCollectionRenderSafely()
    {
        var builder = new ObjectNodeBuilder();
        var values = builder.Build(
            new
            {
                Text = "中文",
                Number = 42,
                Flag = true,
                Date = new DateTime(2026, 11, 12, 8, 30, 0, DateTimeKind.Unspecified),
                Missing = (string?)null,
                Empty = Array.Empty<int>(),
            },
            new BuildOptions());

        Assert.Equal("中文", Text(values, "Text"));
        Assert.Equal("42", Text(values, "Number"));
        Assert.Equal("True", Text(values, "Flag"));
        Assert.Equal("2026-11-12 08:30:00", Text(values, "Date"));
        Assert.True(Assert.IsType<ScalarNode>(Member(values, "Missing")).IsNull);
        Assert.Empty(Assert.IsType<ListNode>(Member(values, "Empty")).Items);
    }

    [Fact]
    public void SharedSubgraphExpansionStopsAtNodeBudget()
    {
        var layer = new Twin();
        for (var i = 0; i < 40; i++)
        {
            layer = new Twin { Left = layer, Right = layer };
        }

        var result = new ObjectNodeBuilder().Build(layer, new BuildOptions { MaxNodes = 500 });

        Assert.True(CountNodes(result) <= 2_000);
        Assert.Contains(
            Flatten(result).OfType<ScalarNode>(),
            node => node.TruncationNote?.Contains("节点上限", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void ExpressionTreeRendersAsText()
    {
        System.Linq.Expressions.Expression<Func<int, bool>> expression = x => x > 1;

        var result = new ObjectNodeBuilder().Build(expression, new BuildOptions());

        Assert.Contains("x =>", Assert.IsType<ScalarNode>(result).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void DictionaryBecomesKeyValueList()
    {
        var result = new ObjectNodeBuilder().Build(
            new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 },
            new BuildOptions());

        var list = Assert.IsType<ListNode>(result);
        Assert.Equal(2, list.Items.Count);
        var pair = Assert.IsType<ObjectNode>(list.Items[0]);
        Assert.Equal("a", Text(pair, "Key"));
        Assert.Equal("1", Text(pair, "Value"));
    }

    [Fact]
    public void PublicFieldsAreIncludedForValueTuple()
    {
        var result = new ObjectNodeBuilder().Build((1, "two"), new BuildOptions());

        Assert.Equal("1", Text(result, "Item1"));
        Assert.Equal("two", Text(result, "Item2"));
    }

    [Fact]
    public void ExpandoObjectRendersAsObjectInsteadOfKeyValueList()
    {
        IDictionary<string, object?> expando = new System.Dynamic.ExpandoObject();
        expando["Column0"] = 0;
        expando["Column1"] = 1;

        var result = new ObjectNodeBuilder().Build(expando, new BuildOptions());

        Assert.IsNotType<ListNode>(result);
        Assert.Equal("0", Text(result, "Column0"));
        Assert.Equal("1", Text(result, "Column1"));
    }

    [Fact]
    public void UnsupportedPropertiesAreSkipped()
    {
        var result = new ObjectNodeBuilder().Build(new WithUnsupported(), new BuildOptions());

        Assert.Equal("1", Text(result, "Good"));
        Assert.DoesNotContain(result.Members, member => member.MemberName == "Bad");
    }

    private static int CountNodes(ObjectNode node) => 1 + Flatten(node).Count();

    private static IEnumerable<ObjectNode> Flatten(ObjectNode node)
    {
        foreach (var member in node.Members)
        {
            yield return member;
            foreach (var nested in Flatten(member))
            {
                yield return nested;
            }
        }

        if (node is ListNode list)
        {
            foreach (var item in list.Items)
            {
                yield return item;
                foreach (var nested in Flatten(item))
                {
                    yield return nested;
                }
            }
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static ObjectNode Member(ObjectNode node, string name) =>
        Assert.Single(node.Members, member => member.MemberName == name);

    private static string Text(ObjectNode node, string name) =>
        Assert.IsType<ScalarNode>(Member(node, name)).Text;

    private sealed class Node
    {
        public Node? Next { get; set; }
    }

    private sealed class Twin
    {
        public Twin? Left { get; set; }

        public Twin? Right { get; set; }
    }

    private sealed class WithUnsupported
    {
        public int Good => 1;

        public int Bad => throw new NotSupportedException();
    }
}
