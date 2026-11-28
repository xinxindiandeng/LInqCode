namespace LinqCode.Abstractions.Errors;

/// <summary>结构化错误：Code 面向日志，MessageKey 面向本地化资源。</summary>
public readonly record struct ErrorDescriptor(
    string Code,
    string MessageKey,
    IReadOnlyList<object> Args,
    ErrorKind Kind = ErrorKind.Expected)
{
    public static ErrorDescriptor Create(string code, string messageKey, params object[] args) =>
        new(code, messageKey, args);
}
