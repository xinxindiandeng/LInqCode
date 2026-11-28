namespace LinqCode.Abstractions.Errors;

/// <summary>可预期失败不抛异常，用 Result 表达。</summary>
public readonly record struct Result<T>(T? Value, ErrorDescriptor? Error)
{
    public bool IsSuccess => Error is null;

    public static Result<T> Success(T value) => new(value, null);

    public static Result<T> Failure(ErrorDescriptor error) => new(default, error);
}
