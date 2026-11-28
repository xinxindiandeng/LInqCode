using System.Text;

namespace LinqCode.Runtime.Connections;

/// <summary>从连接串中剥离密码段（Password/Pwd），保留其余格式。</summary>
public static class ConnectionStringSecrets
{
    public static bool TryExtract(string? connectionString, out string sanitized, out string? password)
    {
        sanitized = connectionString ?? string.Empty;
        password = null;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        var segments = Split(connectionString);
        var kept = new List<string>(segments.Count);
        var found = false;

        foreach (var segment in segments)
        {
            var equals = segment.IndexOf('=');
            if (equals < 0)
            {
                kept.Add(segment);
                continue;
            }

            var key = segment[..equals].Trim().Trim('"', '\'').Trim();
            if (!string.Equals(key, "password", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(key, "pwd", StringComparison.OrdinalIgnoreCase))
            {
                kept.Add(segment);
                continue;
            }

            found = true;
            password = Unquote(segment[(equals + 1)..].Trim());
        }

        if (!found)
        {
            return false;
        }

        sanitized = string.Join(
            ";",
            kept.Where(segment => !string.IsNullOrWhiteSpace(segment)).Select(segment => segment.Trim()));
        return true;
    }

    public static bool ContainsPassword(string? connectionString) =>
        TryExtract(connectionString, out _, out var password) && !string.IsNullOrEmpty(password);

    private static List<string> Split(string text)
    {
        var segments = new List<string>();
        var current = new StringBuilder();
        char quote = '\0';

        foreach (var ch in text)
        {
            if (quote != '\0')
            {
                current.Append(ch);
                if (ch == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            switch (ch)
            {
                case '"' or '\'':
                    quote = ch;
                    current.Append(ch);
                    break;
                case ';':
                    segments.Add(current.ToString());
                    current.Clear();
                    break;
                default:
                    current.Append(ch);
                    break;
            }
        }

        segments.Add(current.ToString());
        return segments;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2
            && (value[0] == '"' || value[0] == '\'')
            && value[^1] == value[0])
        {
            return value[1..^1].Replace(new string(value[0], 2), value[0].ToString(), StringComparison.Ordinal);
        }

        return value;
    }
}
