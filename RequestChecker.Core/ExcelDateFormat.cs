namespace RequestChecker.Core;

internal static class ExcelDateFormat
{
    public static bool HasTime(string? format)
    {
        if (string.IsNullOrEmpty(format))
            return false;

        // A positive Excel date normally uses the first numeric format section.
        // Skip literals, escaped characters, padding and bracketed format modifiers.
        bool quoted = false;
        for (int index = 0; index < format.Length; index++)
        {
            char token = format[index];
            if (token == '"')
            {
                quoted = !quoted;
                continue;
            }
            if (quoted)
                continue;

            if (token is '\\' or '_' or '*')
            {
                index++;
                continue;
            }
            if (token == ';')
                return false;
            if (token == '[')
            {
                int end = format.IndexOf(']', index + 1);
                if (end < 0)
                    return false;

                ReadOnlySpan<char> modifier = format.AsSpan(index + 1, end - index - 1);
                if (modifier.Equals("h", StringComparison.OrdinalIgnoreCase)
                    || modifier.Equals("hh", StringComparison.OrdinalIgnoreCase)
                    || modifier.Equals("m", StringComparison.OrdinalIgnoreCase)
                    || modifier.Equals("mm", StringComparison.OrdinalIgnoreCase)
                    || modifier.Equals("s", StringComparison.OrdinalIgnoreCase)
                    || modifier.Equals("ss", StringComparison.OrdinalIgnoreCase))
                    return true;

                index = end;
                continue;
            }

            if (token is 'h' or 'H' or 's' or 'S'
                || format.AsSpan(index).StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase)
                || format.AsSpan(index).StartsWith("A/P", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
