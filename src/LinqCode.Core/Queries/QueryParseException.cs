namespace LinqCode.Core.Queries;

/// <summary>.linq 头部解析失败。行列均为 1 起。</summary>
public sealed class QueryParseException : Exception
{
    public QueryParseException(string message, int line, int column, Exception? innerException = null)
        : base(message, innerException)
    {
        Line = line;
        Column = column;
    }

    public int Line { get; }

    public int Column { get; }

    public override string Message => base.Message + $"（第 {Line} 行，第 {Column} 列）";
}
