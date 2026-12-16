using System.Globalization;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class TextResultsFormatterTests
{
    private static readonly TextResultsFormatter Formatter = new();

    private static string Lines(params string[] lines) => string.Join(Environment.NewLine, lines);

    [Fact]
    public void RootScalarsKeepNativeForm()
    {
        Assert.Equal("True", Format(true));
        Assert.Equal("hello", Format("hello"));
        Assert.Equal("null", Format(null));
    }

    [Fact]
    public void RootScalarsDoNotFollowMachineCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            // 根标量也会进 CSV/JSON/日志出口，日期与非有限数不能随机器文化变形（AC-LOC-04）。
            Assert.Equal("2026-01-02 03:04:05", Format(new DateTime(2026, 1, 2, 3, 4, 5)));
            Assert.Equal(
                "2026-01-02 03:04:05 +08:00",
                Format(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(8))));
            Assert.Equal("2026-01-02", Format(new DateOnly(2026, 1, 2)));
            Assert.Equal("03:04:05", Format(new TimeOnly(3, 4, 5)));
            Assert.Equal("NaN", Format(double.NaN));
            Assert.Equal("Infinity", Format(double.PositiveInfinity));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ObjectUsesInlineTitleStyleWithNestedScalarRules()
    {
        var node = Build(new
        {
            Flag = false,
            Quote = "a\"b",
            Backslash = "a\\b",
            Backspace = "a\bb",
            FormFeed = "a\fb",
            Newline = "a\nb",
        });

        Assert.Equal(
            Lines(
                "{",
                "  \"Flag\": false,",
                "  \"Quote\": \"a\\\"b\",",
                "  \"Backslash\": \"a\\\\b\",",
                "  \"Backspace\": \"a\\bb\",",
                "  \"FormFeed\": \"a\\fb\",",
                "  \"Newline\": \"a\\nb\"",
                "}"),
            Formatter.Format(node, FormatOptions.Default));
    }

    [Fact]
    public void CollectionsAreMultilineAndEmptyValuesAreInline()
    {
        var node = Build(new
        {
            Items = new[] { "x", "y" },
            EmptyList = Array.Empty<int>(),
            EmptyObject = new object(),
            Nested = new { Id = 1 },
        });

        Assert.Equal(
            Lines(
                "{",
                "  \"Items\": [",
                "    \"x\",",
                "    \"y\"",
                "  ],",
                "  \"EmptyList\": [],",
                "  \"EmptyObject\": {},",
                "  \"Nested\": {",
                "    \"Id\": 1",
                "  }",
                "}"),
            Formatter.Format(node, FormatOptions.Default));
    }

    [Fact]
    public void DatesGuidUriAndEnumsFollowLinqPadConventions()
    {
        var node = Build(new
        {
            Utc = new DateTime(2026, 11, 14, 6, 0, 0, DateTimeKind.Utc),
            Fraction = new DateTime(2026, 11, 14, 6, 0, 0, 123),
            Offset = new DateTimeOffset(2026, 11, 14, 6, 0, 0, 123, TimeSpan.FromHours(8)),
            Span = TimeSpan.FromMinutes(90),
            Uri = new Uri("https://example.com/a?b=1"),
            Guid = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            Day = DayOfWeek.Friday,
        });

        Assert.Equal(
            Lines(
                "{",
                "  \"Utc\": \"2026-11-14T06:00:00Z\",",
                "  \"Fraction\": \"2026-11-14T06:00:00.123\",",
                "  \"Offset\": \"2026-11-14T06:00:00.123+08:00\",",
                "  \"Span\": \"01:30:00\",",
                "  \"Uri\": \"https://example.com/a?b=1\",",
                "  \"Guid\": \"11111111-2222-3333-4444-555555555555\",",
                "  \"Day\": 5",
                "}"),
            Formatter.Format(node, FormatOptions.Default));
    }

    [Fact]
    public void ModernScalarTypesFollowLinqPadConventions()
    {
        var node = Build(new
        {
            Day = new DateOnly(2026, 11, 14),
            Time = new TimeOnly(6, 0, 0, 123),
            Integer = System.Numerics.BigInteger.Parse("123456789012345678901234567890"),
            NaN = double.NaN,
            Infinity = double.PositiveInfinity,
            NegativeInfinity = double.NegativeInfinity,
            SingleInfinity = float.PositiveInfinity,
        });

        Assert.Equal(
            Lines(
                "{",
                "  \"Day\": \"2026-11-14\",",
                "  \"Time\": \"06:00:00.123\",",
                "  \"Integer\": 123456789012345678901234567890,",
                "  \"NaN\": \"NaN\",",
                "  \"Infinity\": \"Infinity\",",
                "  \"NegativeInfinity\": \"-Infinity\",",
                "  \"SingleInfinity\": \"Infinity\"",
                "}"),
            Formatter.Format(node, FormatOptions.Default));
    }

    [Fact]
    public void MaxStringLengthTruncatesScalarValues()
    {
        var node = new ObjectNodeBuilder().Build(
            "abcdefghij",
            new BuildOptions { MaxStringLength = 4 });

        var text = Formatter.Format(node, FormatOptions.Default);

        Assert.Contains("abcd", text, StringComparison.Ordinal);
        Assert.Contains("已截断", text, StringComparison.Ordinal);
        Assert.DoesNotContain("abcdefghij", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultsWriterStopsAfterMaxChunks()
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("q", chunks.Add, new FormatOptions { MaxChunks = 3 });

        for (var i = 0; i < 10; i++)
        {
            writer.WriteText($"line-{i}");
        }

        Assert.Equal(4, chunks.Count);
        Assert.Equal("line-0", chunks[0].Text);
        Assert.Equal("line-2", chunks[2].Text);
        Assert.Contains("输出过多", chunks[3].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void DepthLimitedValuesSayTheyWereCut()
    {
        var node = new ObjectNodeBuilder().Build(
            new { Child = new { X = 1 }, Items = new[] { 1, 2 } },
            new BuildOptions { MaxDepth = 1 });

        // 以前这里打成 {} / []：读起来像「里面真的没有内容」。
        // 截断本身是设计，静默截断才是缺陷 —— 用带引号的省略号，形状仍是 JSON。
        Assert.Equal(
            Lines("{", "  \"Child\": \"…\",", "  \"Items\": \"…\"", "}"),
            Formatter.Format(node, FormatOptions.Default));
    }

    [Fact]
    public void ComplexAndStructuredTextTypesRenderAsLinqPadShows()
    {
        var complex = Build(new { Value = new System.Numerics.Complex(0, 10) });
        Assert.Equal(
            Lines("{", "  \"Value\": <0; 10>", "}"),
            Formatter.Format(complex, FormatOptions.Default));

        using var json = System.Text.Json.JsonDocument.Parse("{\"Name\":\"Alice\",\"Age\":32}");
        Assert.Equal(
            "\"{\\r\\n  \\\"Name\\\": \\\"Alice\\\",\\r\\n  \\\"Age\\\": 32\\r\\n}\"",
            Format(json));

        var xml = System.Xml.Linq.XElement.Parse("<root><child>1</child></root>");
        Assert.Equal(
            "\"<root>\\r\\n  <child>1</child>\\r\\n</root>\"",
            Format(xml));
    }

    [Fact]
    public void RootByteArrayIsNumericListWhileNestedByteArrayIsHex()
    {
        Assert.Equal(
            Lines("[", "  171,", "  15,", "  16", "]"),
            Format(new byte[] { 0xAB, 0x0F, 0x10 }));

        var node = Build(new { Bytes = new byte[] { 0xAB, 0x0F, 0x10 }, Empty = Array.Empty<byte>() });

        Assert.Equal(
            Lines("{", "  \"Bytes\": \"0x AB 0F 10\",", "  \"Empty\": \"byte[0]\"", "}"),
            Formatter.Format(node, FormatOptions.Default));
    }

    private static ObjectNode Build(object? value) =>
        new ObjectNodeBuilder().Build(value, new BuildOptions());

    private static string Format(object? value) =>
        Formatter.Format(Build(value), FormatOptions.Default);
}
