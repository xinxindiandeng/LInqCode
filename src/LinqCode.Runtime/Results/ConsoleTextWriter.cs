using System.Text;

namespace LinqCode.Runtime.Results;

/// <summary>把 Console 输出按行转发到结果面板，保持与 Dump 的顺序。</summary>
public sealed class ConsoleTextWriter : TextWriter
{
    private readonly ResultsWriter _writer;
    private readonly StringBuilder _buffer = new();
    private readonly object _gate = new();

    public ConsoleTextWriter(ResultsWriter writer) => _writer = writer;

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        lock (_gate)
        {
            if (value == '\n')
            {
                FlushLine();
                return;
            }

            if (value == '\r')
            {
                return;
            }

            _buffer.Append(value);
        }
    }

    public override void Write(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        lock (_gate)
        {
            // 用户代码 stdout 的热路径：按 '\n' 分段整体 Append，而不是逐字符 Append。
            // 语义与逐字符版一致：'\r' 一律丢弃（\r\n 与单独 \r 都是），'\n' 触发上屏。
            var span = value.AsSpan();
            while (true)
            {
                var newline = span.IndexOf('\n');
                if (newline < 0)
                {
                    AppendDroppingCarriageReturns(span);
                    return;
                }

                AppendDroppingCarriageReturns(span[..newline]);
                FlushLine();
                span = span[(newline + 1)..];
                if (span.IsEmpty)
                {
                    return;
                }
            }
        }
    }

    /// <summary>整段 Append；只有真的含 '\r' 才走逐字符过滤（绝大多数输出不含）。</summary>
    private void AppendDroppingCarriageReturns(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty)
        {
            return;
        }

        if (span.IndexOf('\r') < 0)
        {
            _buffer.Append(span);
            return;
        }

        foreach (var ch in span)
        {
            if (ch != '\r')
            {
                _buffer.Append(ch);
            }
        }
    }

    public override void WriteLine(string? value)
    {
        lock (_gate)
        {
            _buffer.Append(value);
            FlushLine();
        }
    }

    public override void Flush()
    {
        lock (_gate)
        {
            if (_buffer.Length > 0)
            {
                FlushLine();
            }
        }
    }

    private void FlushLine()
    {
        var line = _buffer.ToString();
        _buffer.Clear();
        _writer.WriteText(line);
    }
}
