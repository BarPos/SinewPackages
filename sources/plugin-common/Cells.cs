using System.Globalization;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Common;

/// <summary>Column types for readers: from typed cells, or guessed from text the way Sinew reads CSV.</summary>
public static class Cells
{
    /// <summary>The Sinew type of a column of .NET values: number, float, bool, date, datetime or text.</summary>
    public static string KindOf(IEnumerable<object?> values)
    {
        string? kind = null;
        foreach (object? value in values)
        {
            string here = value switch
            {
                null => "",
                decimal => "number",
                double => "float",
                bool => "bool",
                DateOnly => "date",
                DateTime => "datetime",
                _ => "text",
            };
            if (here.Length == 0)
            {
                continue;
            }

            if (kind is null)
            {
                kind = here;
            }
            else if (kind != here)
            {
                kind = (kind, here) switch
                {
                    ("number", "float") or ("float", "number") => "float",
                    ("date", "datetime") or ("datetime", "date") => "datetime",
                    _ => "text",
                };
            }
        }

        return kind ?? "text";
    }

    /// <summary>Converts every cell to the column's type, so a column of mixed values holds one type.</summary>
    public static object?[] Unify(IReadOnlyList<object?> values, string kind)
    {
        var result = new object?[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            result[i] = (kind, values[i]) switch
            {
                (_, null) => null,
                ("float", decimal d) => (double)d,
                ("datetime", DateOnly d) => d.ToDateTime(TimeOnly.MinValue),
                ("text", string s) => s,
                ("text", var v) => Text(v),
                (_, var v) => v,
            };
        }

        return result;
    }

    /// <summary>A value as text, the way Sinew prints it.</summary>
    public static string Text(object? value) => value switch
    {
        null => "",
        bool b => b ? "true" : "false",
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        double f => f.ToString("R", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString(dt.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>
    /// Guesses a column's type from its text, as Sinew does for CSV: whole and decimal numbers, true/false,
    /// ISO dates (2026-03-01) and date-times (2026-03-01 14:30 or with a T); anything else is text. Empty is missing.
    /// </summary>
    public static (string Kind, object?[] Values) Guess(IReadOnlyList<string?> texts, bool decimalComma = false)
    {
        var present = texts.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim()).ToList();
        if (present.Count > 0 && present.All(t => ParseNumber(t, decimalComma) is not null))
        {
            return ("number", [.. texts.Select(t => string.IsNullOrWhiteSpace(t) ? null : (object?)ParseNumber(t.Trim(), decimalComma))]);
        }

        if (present.Count > 0 && present.All(t => t.ToLowerInvariant() is "true" or "false"))
        {
            return ("bool", [.. texts.Select(t => string.IsNullOrWhiteSpace(t) ? null : (object?)(t.Trim().ToLowerInvariant() == "true"))]);
        }

        if (present.Count > 0 && present.All(t => ParseDate(t) is not null))
        {
            return ("date", [.. texts.Select(t => string.IsNullOrWhiteSpace(t) ? null : (object?)ParseDate(t.Trim()))]);
        }

        if (present.Count > 0 && present.All(t => ParseDateTime(t) is not null))
        {
            return ("datetime", [.. texts.Select(t => string.IsNullOrWhiteSpace(t) ? null : (object?)ParseDateTime(t.Trim()))]);
        }

        return ("text", [.. texts.Select(t => string.IsNullOrEmpty(t) ? null : (object?)t)]);
    }

    /// <summary>A number such as -12.50 (or -12,50 with a decimal comma); null when the text is not one.</summary>
    public static decimal? ParseNumber(string text, bool decimalComma = false)
    {
        if (text.Length == 0 || text.Length > 40)
        {
            return null;
        }

        int start = text[0] is '-' or '+' ? 1 : 0;
        if (start == text.Length)
        {
            return null;
        }

        char point = decimalComma ? ',' : '.';
        bool seenPoint = false;
        int digitsBefore = 0;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (c == point && !seenPoint && i > start && i < text.Length - 1)
            {
                seenPoint = true;
                continue;
            }

            if (!char.IsAsciiDigit(c))
            {
                return null;
            }

            if (!seenPoint)
            {
                digitsBefore++;
            }
        }

        // 007 stays text, like an id; 0.5 and 0 are numbers
        if (digitsBefore > 1 && text[start] == '0')
        {
            return null;
        }

        return decimal.TryParse(decimalComma ? text.Replace(',', '.') : text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)
            ? value
            : null;
    }

    public static DateOnly? ParseDate(string text)
        => text.Length == 10 && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static readonly string[] DateTimeFormats =
        ["yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm:ss.FFFFFFF"];

    public static DateTime? ParseDateTime(string text)
        => DateTime.TryParseExact(text.TrimEnd('Z'), DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;

    /// <summary>The encoding named in options (such as windows-1250), or <paramref name="fallback"/>.</summary>
    public static Encoding EncodingFrom(IReadOnlyDictionary<string, object?> options, Encoding fallback)
    {
        if (!options.TryGetValue("encoding", out var value) || value is null)
        {
            return fallback;
        }

        if (value is not string name)
        {
            throw new SinewPluginException("encoding must be text, such as \"windows-1250\"");
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            return Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            throw new SinewPluginException($"unknown encoding '{name}'; try \"utf-8\" or \"windows-1250\"");
        }
    }

    /// <summary>Builds a table from columns of values, giving each column one type.</summary>
    public static SinewTable Table(IReadOnlyList<string> names, IReadOnlyList<IReadOnlyList<object?>> columns)
    {
        int rows = columns.Count == 0 ? 0 : columns.Max(c => c.Count);
        var kinds = columns.Select(c => KindOf(c)).ToList();
        var unified = columns.Select((c, i) => Unify(c, kinds[i])).ToList();
        var table = new List<IReadOnlyList<object?>>(rows);
        for (int r = 0; r < rows; r++)
        {
            table.Add([.. unified.Select(c => r < c.Length ? c[r] : null)]);
        }

        return new SinewTable([.. UniqueNames(names).Select((n, i) => new SinewColumn(n, kinds[i]))], table);
    }

    /// <summary>Names made unique (a, a_2) and never empty (column3).</summary>
    public static List<string> UniqueNames(IReadOnlyList<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>(names.Count);
        for (int i = 0; i < names.Count; i++)
        {
            string name = string.IsNullOrWhiteSpace(names[i]) ? $"column{i + 1}" : names[i].Trim();
            string unique = name;
            for (int n = 2; !seen.Add(unique); n++)
            {
                unique = $"{name}_{n}";
            }

            result.Add(unique);
        }

        return result;
    }

    /// <summary>Reads an option of the given type, or the default when it is not given.</summary>
    public static T Option<T>(IReadOnlyDictionary<string, object?> options, string name, T fallback, string expected)
    {
        if (!options.TryGetValue(name, out var value) || value is null)
        {
            return fallback;
        }

        if (typeof(T) == typeof(int) && value is decimal d && d == Math.Floor(d) && d >= 0 && d <= int.MaxValue)
        {
            return (T)(object)(int)d;
        }

        return value is T typed ? typed : throw new SinewPluginException($"option '{name}' must be {expected}");
    }

    /// <summary>Refuses options this reader does not know, naming the ones it does.</summary>
    public static void OnlyOptions(IReadOnlyDictionary<string, object?> options, string format, params string[] known)
    {
        foreach (string key in options.Keys)
        {
            if (!known.Contains(key, StringComparer.Ordinal))
            {
                throw new SinewPluginException($"read {format} has no option '{key}'; options: {(known.Length == 0 ? "none" : string.Join(", ", known))}");
            }
        }
    }
}
