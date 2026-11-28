namespace LinqCode.Debugger.Dap;

/// <summary>
/// 把适配器那串机器可读的异常信息整理成一句人能读的话。
/// </summary>
/// <remarks>
/// netcoredbg 的 <c>exceptionInfo</c> 返回（实测 3.2.0）：
/// <code>
/// exceptionId = "CLR/System.DivideByZeroException"
/// description = "Exception thrown: 'System.DivideByZeroException' in LpQuery_8b3f.dll: 'Attempted to divide by zero.'"
/// </code>
/// 把两者直接拼起来会得到「类型名出现两次 + 一个随机临时程序集名」，用户既读不下去也没法据此行动。
/// 这里只做两件确定性的事：去掉适配器的类别前缀、从套话里抠出真正的异常消息；
/// <b>抠不出来就原样保留</b>——宁可显示一句丑的原文，也不要丢掉唯一的信息。
/// </remarks>
internal static class DapExceptionText
{
    /// <summary>netcoredbg 给托管异常加的分类前缀（另有 <c>Native/</c> 等，一并当作显示噪声去掉）。</summary>
    private static readonly string[] AdapterPrefixes = ["CLR/", "Native/"];

    /// <summary>
    /// 组合「类型：消息」。任一为空时退化为另一个；都为空返回 null。
    /// </summary>
    public static string? Compose(string? exceptionId, string? description)
    {
        var type = TrimPrefix(exceptionId);
        var message = ExtractMessage(description);

        if (message is not null)
        {
            return type is null ? message : $"{type}: {message}";
        }

        if (type is null)
        {
            return string.IsNullOrWhiteSpace(description) ? null : description;
        }

        // 抠不出消息时不要重复类型名：description 里通常已经带着它。
        if (string.IsNullOrWhiteSpace(description)
            || description.Contains(type, StringComparison.Ordinal))
        {
            return string.IsNullOrWhiteSpace(description) ? type : description;
        }

        return $"{type}: {description}";
    }

    /// <summary>去掉 <c>CLR/</c> 这类类别前缀后的异常类型全名。</summary>
    private static string? TrimPrefix(string? exceptionId)
    {
        if (string.IsNullOrWhiteSpace(exceptionId))
        {
            return null;
        }

        var value = exceptionId.Trim();
        foreach (var prefix in AdapterPrefixes)
        {
            if (value.StartsWith(prefix, StringComparison.Ordinal))
            {
                value = value[prefix.Length..];
                break;
            }
        }

        return value.Length == 0 ? null : value;
    }

    /// <summary>
    /// 从 <c>Exception thrown: 'T' in asm: 'msg'</c> 里取出 <c>msg</c>。
    /// 切分点取「<c>in</c> 之后的第一处 <c>: '</c>」，而不是最后一处：
    /// 异常消息自身带 <c>: '</c>（如 <c>bad state: 'x' is null</c>）时后者会把消息腰斩。
    /// </summary>
    private static string? ExtractMessage(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var text = description.TrimEnd();
        if (!text.EndsWith('\''))
        {
            return null;
        }

        var assemblyMarker = text.IndexOf(" in ", StringComparison.Ordinal);
        if (assemblyMarker < 0)
        {
            // 没有「在哪个程序集里抛的」这段套话：形状不认识，交给调用方原样显示。
            return null;
        }

        var start = text.IndexOf(": '", assemblyMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var message = text[(start + 3)..^1].Trim();
        return message.Length == 0 ? null : message;
    }
}
