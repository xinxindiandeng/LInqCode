using System.Text;

namespace Lp.Runtime.Results;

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
            foreach (var ch in value)
            {
                if (ch == '\n')
                {
                    FlushLine();
                }
                else if (ch != '\r')
                {
                    _buffer.Append(ch);
                }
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
