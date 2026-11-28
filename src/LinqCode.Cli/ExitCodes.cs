using LinqCode.Abstractions.Execution;

namespace LinqCode.Cli;

/// <summary>lprun 退出码：便于 CI 区分参数、编译、运行失败。</summary>
public static class ExitCodes
{
    public const int Success = 0;

    public const int Failure = 1;

    public const int Usage = 2;

    public const int CompileError = 3;

    public const int RuntimeError = 4;

    public const int Cancelled = 130;

    public static int From(QueryStatus status) =>
        status switch
        {
            QueryStatus.Completed => Success,
            QueryStatus.Cancelled => Cancelled,
            _ => RuntimeError,
        };
}
