using System.Globalization;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Tables;

/// <summary>Colours, as #rrggbb, matching Sinew's chart palette.</summary>
public static class Palette
{
    public const string Highlight = "#fff3bf";
    public const string Bar = "#6aabf1";
    public const string Stripe = "#f4f6f8";

    private static readonly Dictionary<string, string> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["blue"] = "#257de0",
        ["orange"] = "#f47230",
        ["aqua"] = "#00b894",
        ["yellow"] = "#f2a600",
        ["magenta"] = "#ee7fac",
        ["green"] = "#008a17",
        ["violet"] = "#6a4ce2",
        ["purple"] = "#6a4ce2",
        ["red"] = "#ec4647",
        ["gray"] = "#a3a3a3",
        ["grey"] = "#a3a3a3",
        ["black"] = "#191919",
        ["white"] = "#ffffff",
        ["highlight"] = Highlight,
    };

    /// <summary>Light and dark ends of each colour ramp.</summary>
    private static readonly Dictionary<string, (string Light, string Dark)> RampEnds = new()
    {
        ["blue"] = ("#e6f0fc", "#0e3d7e"),
        ["green"] = ("#e5f5e8", "#0b5d18"),
        ["red"] = ("#fde8e8", "#9b1c1d"),
        ["orange"] = ("#fdeee5", "#a6400d"),
        ["purple"] = ("#efebfc", "#3b2591"),
        ["gray"] = ("#f2f2f2", "#3d3d3d"),
    };

    /// <summary>A colour name or #rrggbb, as #rrggbb.</summary>
    public static string Parse(string color, string function)
    {
        if (Named.TryGetValue(color, out var named))
        {
            return named;
        }

        if (color.Length == 7 && color[0] == '#' && color[1..].All(Uri.IsHexDigit))
        {
            return color.ToLowerInvariant();
        }

        throw new SinewPluginException($"'{color}' is not a colour; use a name such as \"red\" or a code such as \"#ffcc00\"");
    }

    /// <summary>The ramp colour at <paramref name="t"/> from 0 to 1 (or -1 to 1 for the diverging ramp).</summary>
    public static string Ramp(string ramp, double t)
    {
        if (ramp == "diverging")
        {
            return t < 0 ? Mix("#ffffff", "#c62f30", -t) : Mix("#ffffff", "#1757ac", t);
        }

        var (light, dark) = RampEnds.GetValueOrDefault(ramp, RampEnds["blue"]);
        return Mix(light, dark, t);
    }

    /// <summary>Dark text on light fills, white on dark ones.</summary>
    public static string TextOn(string fill) => Luminance(fill) > 0.45 ? "#191919" : "#ffffff";

    public static (int R, int G, int B) Rgb(string color)
        => (Convert.ToInt32(color[1..3], 16), Convert.ToInt32(color[3..5], 16), Convert.ToInt32(color[5..7], 16));

    private static string Mix(string a, string b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        var (r1, g1, b1) = Rgb(a);
        var (r2, g2, b2) = Rgb(b);
        int Lerp(int x, int y) => (int)Math.Round(x + ((y - x) * t));
        return $"#{Lerp(r1, r2):x2}{Lerp(g1, g2):x2}{Lerp(b1, b2):x2}";
    }

    private static double Luminance(string color)
    {
        var (r, g, b) = Rgb(color);
        static double Channel(int c)
        {
            double v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(r)) + (0.7152 * Channel(g)) + (0.0722 * Channel(b));
    }
}

/// <summary>Turns a styled table into a document table: the columns to show, every cell formatted and coloured.</summary>
public static class Layout
{
    private static readonly string[] Marks = ["¹", "²", "³", "⁴", "⁵", "⁶", "⁷", "⁸", "⁹"];

    public static DocTable Build(Styled s)
    {
        var table = s.Table;
        var order = (s.Order ?? [.. table.Columns.Select(c => c.Name)])
            .Where(c => !s.Hidden.Contains(c) && c != s.GroupBy && s.IndexOf(c) >= 0)
            .ToList();
        var indexes = order.Select(c => s.IndexOf(c)).ToList();

        // footnote marks go on the headers of the columns they are about
        var marks = new Dictionary<string, string>();
        var notes = new List<string>();
        int mark = 0;
        foreach (var (text, column) in s.Notes)
        {
            if (column is null)
            {
                notes.Add(text);
                continue;
            }

            string sign = mark < Marks.Length ? Marks[mark] : $"({mark + 1})";
            mark++;
            marks[column] = marks.GetValueOrDefault(column, "") + sign;
            notes.Add($"{sign} {text}");
        }

        var columns = new List<DocColumn>();
        foreach (int i in indexes)
        {
            var info = table.Columns[i];
            var format = s.Formats.GetValueOrDefault(info.Name);
            string align = s.Aligns.GetValueOrDefault(info.Name)
                ?? (info.Type is "number" or "float" && !s.Sparks.Contains(info.Name) ? "right" : "left");
            columns.Add(new DocColumn(
                info.Name,
                s.Labels.GetValueOrDefault(info.Name, info.Name) + marks.GetValueOrDefault(info.Name, ""),
                info.Type,
                format?.Style is "percent" or "scientific" ? null : info.Unit,
                format?.Places ?? info.Places,
                align));
        }

        var spanners = new List<DocSpanner>();
        foreach (var (label, spanned) in s.Spanners)
        {
            var at = spanned.Select(c => order.IndexOf(c)).Where(p => p >= 0).ToList();
            if (at.Count > 0)
            {
                spanners.Add(new DocSpanner(label, at.Min(), at.Max()));
            }
        }

        var ranges = new Dictionary<int, (decimal Min, decimal Max)>();
        foreach (int i in indexes)
        {
            string name = table.Columns[i].Name;
            if (s.Scales.ContainsKey(name) || s.Bars.ContainsKey(name) || s.Icons.ContainsKey(name))
            {
                var values = table.Rows.Select(r => Data.Number(r[i])).OfType<decimal>().ToList();
                ranges[i] = values.Count == 0 ? (0, 0) : (values.Min(), values.Max());
            }
        }

        var rows = new List<DocRow>();
        int bodyIndex = 0;
        void AddBody(IReadOnlyList<object?> row)
        {
            var rowStyle = s.Rules.Where(r => r.Row && r.Matches(row[s.IndexOf(r.Column)])).ToList();
            var cells = new List<DocCell>();
            foreach (int i in indexes)
            {
                cells.Add(Cell(s, table.Columns[i], row[i], ranges, rowStyle, bodyIndex));
            }

            rows.Add(new DocRow(cells));
            bodyIndex++;
        }

        if (s.GroupBy is { } groupBy)
        {
            int g = s.IndexOf(groupBy);
            foreach (var group in table.Rows.GroupBy(r => Data.Key(r[g])))
            {
                var first = group.First()[g];
                rows.Add(new DocRow([new DocCell(first, first is null ? "missing" : Format(first, table.Columns[g], s.Formats.GetValueOrDefault(groupBy)), new DocCellStyle(Bold: true), Math.Max(1, indexes.Count))], "group"));
                bodyIndex = 0;
                foreach (var row in group)
                {
                    AddBody(row);
                }

                if (s.Subtotals is { } fn)
                {
                    rows.Add(Aggregate(s, indexes, [.. group], fn, null, "Subtotal", "subtotal"));
                }
            }
        }
        else
        {
            foreach (var row in table.Rows)
            {
                AddBody(row);
            }
        }

        if (s.Totals is { } totals)
        {
            rows.Add(Aggregate(s, indexes, table.Rows, totals.Function, totals.Columns, totals.Label, "total"));
        }

        return new DocTable(columns, rows, s.Title, s.Subtitle, spanners.Count == 0 ? null : spanners, notes.Count == 0 ? null : notes, s.Source);
    }

    private static DocCell Cell(Styled s, SinewColumn column, object? value, Dictionary<int, (decimal Min, decimal Max)> ranges, List<Rule> rowRules, int bodyIndex)
    {
        int index = s.IndexOf(column.Name);
        string? background = null;
        string? color = null;
        bool bold = false;
        double? bar = null;

        if (s.Stripe && bodyIndex % 2 == 1)
        {
            background = Palette.Stripe;
        }

        // whole-row rules first, so a column's own colours and rules show on top of them
        foreach (var rule in rowRules)
        {
            background = rule.Background ?? background;
            color = rule.Color ?? (rule.Background is not null ? Palette.TextOn(rule.Background) : color);
            bold |= rule.Bold;
        }

        if (s.Scales.TryGetValue(column.Name, out var ramp) && Data.Number(value) is decimal n && ranges.TryGetValue(index, out var range))
        {
            double t;
            if (ramp == "diverging")
            {
                decimal reach = Math.Max(Math.Abs(range.Min), Math.Abs(range.Max));
                t = reach == 0 ? 0 : (double)(n / reach);
            }
            else
            {
                t = range.Max == range.Min ? 0.5 : (double)((n - range.Min) / (range.Max - range.Min));
            }

            background = Palette.Ramp(ramp, t);
            color = Palette.TextOn(background);
        }

        if (s.Bars.ContainsKey(column.Name) && Data.Number(value) is decimal b && ranges.TryGetValue(index, out var span))
        {
            decimal low = Math.Min(0, span.Min);
            decimal high = Math.Max(0, span.Max);
            bar = high == low ? 0 : (double)((b - low) / (high - low));
        }

        foreach (var rule in s.Rules.Where(r => !r.Row && r.Column == column.Name && r.Matches(value)))
        {
            background = rule.Background ?? background;
            color = rule.Color ?? (rule.Background is not null ? Palette.TextOn(rule.Background) : color);
            bold |= rule.Bold;
        }

        string text = s.Sparks.Contains(column.Name)
            ? Sparkline(value)
            : value is null ? "" : Format(value, column, s.Formats.GetValueOrDefault(column.Name));
        if (s.Icons.TryGetValue(column.Name, out var icons) && icons.For(value, ranges.GetValueOrDefault(index)) is var (icon, tint))
        {
            text = icons.Only ? icon : $"{icon} {text}";

            // a colour chosen for the cell, or needed on its background, wins over the icon's
            color ??= tint;
        }

        var style = background is null && color is null && !bold && bar is null ? null : new DocCellStyle(background, color, bold, Bar: bar);
        return new DocCell(value, text, style);
    }

    private static DocRow Aggregate(Styled s, List<int> indexes, IReadOnlyList<IReadOnlyList<object?>> rows, string function, List<string>? only, string label, string kind)
    {
        var cells = new List<DocCell>();
        for (int c = 0; c < indexes.Count; c++)
        {
            var column = s.Table.Columns[indexes[c]];
            bool numeric = column.Type is "number" or "float" && !s.Sparks.Contains(column.Name);
            if (numeric && (only is null || only.Contains(column.Name)))
            {
                var values = rows.Select(r => Data.Number(r[indexes[c]])).OfType<decimal>().ToList();
                decimal? result = Compute(function, values);
                object? value = result is decimal d && column.Type == "float" ? (object)(double)d : result;
                var format = s.Formats.GetValueOrDefault(column.Name);
                if (function == "count")
                {
                    format = new NumberStyle("number", 0, null);
                }

                cells.Add(new DocCell(value, value is null ? "" : Format(value, function == "count" ? column with { Unit = null } : column, format), new DocCellStyle(Bold: true)));
            }
            else
            {
                cells.Add(new DocCell(c == 0 ? label : null, c == 0 ? label : "", new DocCellStyle(Bold: true)));
            }
        }

        return new DocRow(cells, kind);
    }

    private static decimal? Compute(string function, List<decimal> values)
    {
        if (function == "count")
        {
            return values.Count;
        }

        if (values.Count == 0)
        {
            return null;
        }

        return function switch
        {
            "mean" => values.Sum() / values.Count,
            "median" => Median(values),
            "min" => values.Min(),
            "max" => values.Max(),
            _ => values.Sum(),
        };
    }

    private static decimal Median(List<decimal> values)
    {
        var sorted = values.Order().ToList();
        int mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    private static readonly Dictionary<string, string> Before = new(StringComparer.OrdinalIgnoreCase)
    {
        ["$"] = "$",
        ["usd"] = "$",
        ["€"] = "€",
        ["eur"] = "€",
        ["£"] = "£",
        ["gbp"] = "£",
        ["¥"] = "¥",
        ["jpy"] = "¥",
    };

    /// <summary>A cell's text.</summary>
    public static string Format(object value, SinewColumn column, NumberStyle? style)
    {
        switch (value)
        {
            case string text:
                return text;
            case bool b:
                return b ? "true" : "false";
            case DateOnly date:
                return date.ToString(style?.Pattern ?? "yyyy-MM-dd", CultureInfo.InvariantCulture);
            case DateTime dt:
                return dt.ToString(style?.Pattern ?? (dt.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm"), CultureInfo.InvariantCulture);
            case SinewQuantity q:
                return Format(q.Value, column with { Unit = q.Unit }, style);
            case decimal or double:
                return Number(value, column, style);
            case System.Collections.IEnumerable list:
                return string.Join(", ", list.Cast<object?>().Select(v => v is null ? "missing" : Format(v, column, null)));
            default:
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }
    }

    private static string Number(object value, SinewColumn column, NumberStyle? style)
    {
        double asDouble = value is double f ? f : (double)(decimal)value;
        if (!double.IsFinite(asDouble))
        {
            return double.IsNaN(asDouble) ? "nan" : asDouble > 0 ? "inf" : "-inf";
        }

        decimal number = value is decimal d ? d : Math.Abs(asDouble) < 7.9e28 ? (decimal)asDouble : 0;
        string kind = style?.Style ?? "number";
        int? places = style?.Places ?? column.Places;
        string? unit = column.Unit;
        switch (kind)
        {
            case "percent":
                return Grouped(number * 100, places ?? 0) + "%";
            case "scientific":
                return asDouble.ToString(places is int p ? "0." + new string('0', Math.Max(p, 0)) + "e+00" : "0.##e+00", CultureInfo.InvariantCulture)
                    .Replace("0.e", "0e", StringComparison.Ordinal);
            case "compact":
            {
                decimal size = Math.Abs(number);
                (decimal divisor, string suffix) = size >= 1_000_000_000_000m ? (1_000_000_000_000m, "T")
                    : size >= 1_000_000_000m ? (1_000_000_000m, "B")
                    : size >= 1_000_000m ? (1_000_000m, "M")
                    : size >= 1_000m ? (1_000m, "K")
                    : (1m, "");
                string text = Grouped(number / divisor, suffix.Length == 0 ? places ?? Natural(number) : places ?? 1) + suffix;
                return WithUnit(text, unit);
            }

            case "currency":
                return WithUnit(Grouped(number, places ?? 2), unit);
            case "plain":
                return WithUnit(places is int pl ? Math.Round(number, pl, MidpointRounding.AwayFromZero).ToString("F" + pl, CultureInfo.InvariantCulture)
                    : value is double ? asDouble.ToString("R", CultureInfo.InvariantCulture) : number.ToString(CultureInfo.InvariantCulture), unit);
            default:
                return WithUnit(Grouped(number, places ?? (value is double ? Math.Min(Natural(number), 6) : Natural(number))), unit);
        }
    }

    /// <summary>The decimal places a number has as written.</summary>
    private static int Natural(decimal number) => (decimal.GetBits(number)[3] >> 16) & 0xFF;

    private static string Grouped(decimal number, int places)
        => Math.Round(number, places, MidpointRounding.AwayFromZero).ToString("#,0" + (places > 0 ? "." + new string('0', places) : ""), CultureInfo.InvariantCulture);

    private static string WithUnit(string number, string? unit)
    {
        if (unit is null)
        {
            return number;
        }

        if (Before.TryGetValue(unit, out var symbol))
        {
            return number.StartsWith('-') ? "-" + symbol + number[1..] : symbol + number;
        }

        return number + " " + unit;
    }

    private static readonly char[] Ticks = ['▁', '▂', '▃', '▄', '▅', '▆', '▇', '█'];

    /// <summary>▁▂▃▅▇ from a list of numbers.</summary>
    public static string Sparkline(object? value)
    {
        if (value is not System.Collections.IEnumerable list || value is string)
        {
            return value is null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }

        var numbers = list.Cast<object?>().Select(Data.Number).ToList();
        var known = numbers.OfType<decimal>().ToList();
        if (known.Count == 0)
        {
            return "";
        }

        decimal min = known.Min();
        decimal max = known.Max();
        var sb = new StringBuilder();
        foreach (var n in numbers)
        {
            sb.Append(n is decimal v ? Ticks[max == min ? 3 : (int)Math.Round((v - min) / (max - min) * (Ticks.Length - 1))] : ' ');
        }

        return sb.ToString();
    }
}
