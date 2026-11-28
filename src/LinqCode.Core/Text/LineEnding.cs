namespace LinqCode.Core.Text;

public enum LineEnding
{
    None,
    Lf,
    CrLf,
    Cr,
    Mixed,
}

public static class LineEndings
{
    public static LineEnding Detect(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var crlf = 0;
        var lf = 0;
        var cr = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    crlf++;
                    i++;
                }
                else
                {
                    cr++;
                }
            }
            else if (text[i] == '\n')
            {
                lf++;
            }
        }

        var kinds = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0);
        if (kinds == 0)
        {
            return LineEnding.None;
        }

        if (kinds > 1)
        {
            return LineEnding.Mixed;
        }

        return crlf > 0 ? LineEnding.CrLf : lf > 0 ? LineEnding.Lf : LineEnding.Cr;
    }

    public static string Normalize(string text, LineEnding ending)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        return ending switch
        {
            LineEnding.CrLf => normalized.Replace("\n", "\r\n", StringComparison.Ordinal),
            LineEnding.Cr => normalized.Replace('\n', '\r'),
            _ => normalized,
        };
    }

    public static string ToNewLine(LineEnding ending) => ending switch
    {
        LineEnding.CrLf => "\r\n",
        LineEnding.Cr => "\r",
        _ => "\n",
    };
}
