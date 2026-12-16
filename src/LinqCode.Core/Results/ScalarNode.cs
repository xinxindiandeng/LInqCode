using System.Globalization;
using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LinqCode.Core.Limits;

namespace LinqCode.Core.Results;

/// <summary>标量节点。字符串、数字、布尔、日期、枚举与 null 都走这里。</summary>
public sealed class ScalarNode : ObjectNode
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public ScalarNode(object? value, string text, string? typeName, bool isNull)
        : base(ObjectNodeKind.Scalar, typeName)
    {
        Value = value;
        Text = text;
        IsNull = isNull;
    }

    public object? Value { get; }

    public string Text { get; }

    public bool IsNull { get; }

    public static ScalarNode From(object? value) => From(value, ResultLimits.Default);

    public static ScalarNode From(object? value, ResultLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (value is null)
        {
            return new ScalarNode(null, "null", null, isNull: true);
        }

        var typeName = value.GetType().Name;
        var text = Format(value, limits);
        return new ScalarNode(value, text, typeName, isNull: false);
    }

    private static string Format(object value, ResultLimits limits) => value switch
    {
        string text => limits.Clamp(text),
        char ch => ch.ToString(),
        bool boolean => boolean ? "True" : "False",
        DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset offset => offset.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => FormatTime(time),
        BigInteger integer => integer.ToString(CultureInfo.InvariantCulture),
        Complex complex => FormatComplex(complex),
        JsonDocument document => limits.Clamp(NormalizeNewlines(JsonSerializer.Serialize(document.RootElement, JsonOptions))),
        JsonNode json => limits.Clamp(NormalizeNewlines(json.ToJsonString(JsonOptions))),
        XNode xml => limits.Clamp(NormalizeNewlines(xml.ToString())),
        XName name => limits.Clamp(name.ToString()),
        XNamespace ns => limits.Clamp(ns.ToString()),
        TimeSpan span => span.ToString(),
        Guid guid => guid.ToString("D"),
        Enum enumeration => enumeration.ToString(),
        byte[] bytes => string.Create(CultureInfo.InvariantCulture, $"byte[{bytes.Length}]"),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
        _ => limits.Clamp(value.ToString() ?? string.Empty),
    };

    private static string FormatTime(TimeOnly time)
    {
        var text = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        var fraction = time.Ticks % TimeSpan.TicksPerSecond;
        if (fraction == 0)
        {
            return text;
        }

        Span<char> digits = stackalloc char[7];
        fraction.TryFormat(digits, out _, "D7", CultureInfo.InvariantCulture);
        return text + "." + digits.TrimEnd('0').ToString();
    }

    private static string FormatComplex(Complex value) =>
        $"<{value.Real.ToString(CultureInfo.InvariantCulture)}; {value.Imaginary.ToString(CultureInfo.InvariantCulture)}>";

    private static string NormalizeNewlines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
}
