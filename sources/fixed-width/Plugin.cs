using System.Globalization;
using System.Text;
using BarPos.Sinew.Sdk;
using SinewPlugins.Common;

namespace SinewPlugins.FixedWidth;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "fixed_width";

    public void Register(IPluginRegistry registry) => registry.AddReader(new FixedWidthReader());
}

/// <summary>
/// <c>read fwf "bank.txt"</c>: a text file whose columns sit at fixed positions. Without options the columns
/// are found from the blank gutters that run down every line, and the first line holds the names. Or say where
/// they are: <c>with { widths: [10, 6, 12] }</c> (with names: […] or a header line), or
/// <c>with { columns: { account: "1-10", amount: "11-16" } }</c>, positions counted from 1 and inclusive.
/// Other options: header (true or false), skip (lines before the table), decimal ("," for 12,50), encoding.
/// </summary>
public sealed class FixedWidthReader : IReader
{
    public string Format => "fwf";

    public SinewTable Read(string source, IReadOnlyDictionary<string, object?> options)
    {
        Cells.OnlyOptions(options, "fwf", "widths", "names", "columns", "header", "skip", "decimal", "encoding");
        if (!File.Exists(source))
        {
            throw new SinewPluginException($"file not found: {source}");
        }

        var encoding = Cells.EncodingFrom(options, new UTF8Encoding(false));
        int skip = Cells.Option(options, "skip", 0, "a whole number of lines");
        string decimalMark = Cells.Option(options, "decimal", ".", "\".\" or \",\"");
        if (decimalMark is not ("." or ","))
        {
            throw new SinewPluginException("decimal must be \".\" or \",\"");
        }

        var lines = File.ReadAllLines(source, encoding).Skip(skip).Where(l => l.Trim().Length > 0).Select(l => l.TrimEnd('\r')).ToList();
        var names = Strings(options, "names");
        var widths = Numbers(options, "widths");
        var columns = options.GetValueOrDefault("columns");
        if (columns is not null && (widths is not null || names is not null))
        {
            throw new SinewPluginException("give columns, or widths (with names), not both");
        }

        List<(int Start, int End)> spans;
        bool header;
        if (columns is IReadOnlyDictionary<string, object?> named)
        {
            names = [.. named.Keys];
            spans = [.. named.Select(c => Positions(c.Key, c.Value))];
            header = Cells.Option(options, "header", false, "true or false");
        }
        else if (columns is not null)
        {
            throw new SinewPluginException("columns must be a record of positions, such as { account: \"1-10\", amount: \"11-16\" }");
        }
        else
        {
            if (widths is not null)
            {
                spans = [];
                int start = 0;
                foreach (decimal width in widths)
                {
                    if (width < 1 || width != Math.Floor(width))
                    {
                        throw new SinewPluginException("widths must be whole numbers of characters, at least 1");
                    }

                    spans.Add((start, start + (int)width));
                    start += (int)width;
                }
            }
            else
            {
                spans = Gutters(lines);
            }

            header = Cells.Option(options, "header", names is null, "true or false");
            if (names is not null && names.Count != spans.Count)
            {
                throw new SinewPluginException($"names has {names.Count} names for {spans.Count} columns");
            }
        }

        var body = header ? lines.Skip(1).ToList() : lines;
        if (names is null)
        {
            names = header && lines.Count > 0
                ? [.. spans.Select(s => Slice(lines[0], s).Trim())]
                : [.. spans.Select((_, i) => $"column{i + 1}")];
        }

        var data = spans.Select(span =>
        {
            var texts = body.Select(line => (string?)Slice(line, span).Trim()).ToList();
            return (IReadOnlyList<object?>)Cells.Guess(texts, decimalMark == ",").Values;
        }).ToList();
        return Cells.Table(names, data);
    }

    private static string Slice(string line, (int Start, int End) span)
        => span.Start >= line.Length ? "" : line[span.Start..Math.Min(span.End, line.Length)];

    /// <summary>"1-10" → characters 0 to 10 (end exclusive); "11" → one character.</summary>
    private static (int, int) Positions(string name, object? value)
    {
        if (value is decimal single && single >= 1 && single == Math.Floor(single))
        {
            return ((int)single - 1, (int)single);
        }

        if (value is string text)
        {
            string[] parts = text.Split('-', 2, StringSplitOptions.TrimEntries);
            if (int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int from) && from >= 1)
            {
                if (parts.Length == 1)
                {
                    return (from - 1, from);
                }

                if (int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int to) && to >= from)
                {
                    return (from - 1, to);
                }
            }
        }

        throw new SinewPluginException($"column {name}: positions must be text such as \"1-10\", counted from 1");
    }

    /// <summary>Columns separated by gutters: character positions that are blank on every line.</summary>
    private static List<(int, int)> Gutters(List<string> lines)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        int width = lines.Max(l => l.Length);
        var blank = new bool[width];
        for (int i = 0; i < width; i++)
        {
            blank[i] = lines.All(l => i >= l.Length || char.IsWhiteSpace(l[i]));
        }

        var spans = new List<(int, int)>();
        int? start = null;
        for (int i = 0; i <= width; i++)
        {
            bool isBlank = i == width || blank[i];
            if (!isBlank && start is null)
            {
                start = i;
            }
            else if (isBlank && start is int s)
            {
                spans.Add((s, i));
                start = null;
            }
        }

        // widen each column to the start of the next, so right-aligned numbers keep their digits
        for (int i = 0; i < spans.Count; i++)
        {
            int begin = i == 0 ? 0 : spans[i - 1].Item2;
            int end = i == spans.Count - 1 ? width : spans[i + 1].Item1;
            spans[i] = (begin, end);
        }

        return spans;
    }

    private static List<string>? Strings(IReadOnlyDictionary<string, object?> options, string name)
    {
        if (!options.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        return value is IEnumerable<object?> list && list.All(v => v is string)
            ? [.. list.Cast<string>()]
            : throw new SinewPluginException($"{name} must be a list of text, such as [\"account\", \"amount\"]");
    }

    private static List<decimal>? Numbers(IReadOnlyDictionary<string, object?> options, string name)
    {
        if (!options.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        return value is IEnumerable<object?> list && list.All(v => v is decimal)
            ? [.. list.Cast<decimal>()]
            : throw new SinewPluginException($"{name} must be a list of numbers, such as [10, 6, 12]");
    }
}
