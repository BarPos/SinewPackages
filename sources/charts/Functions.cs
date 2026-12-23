using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Charts;

/// <summary>
/// Functions that change a chart, used after it: <c>chart(t, x: month, y: sales) + line() | charts.annotate(@2026-03-01, 120, "launch")</c>.
/// </summary>
public static class ChartFunctions
{
    public static readonly IReadOnlyDictionary<string, string[]> Palettes = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["okabe-ito"] = ["#E69F00", "#56B4E9", "#009E73", "#F0E442", "#0072B2", "#D55E00", "#CC79A7", "#000000"],
        ["bright"] = ["#4477AA", "#EE6677", "#228833", "#CCBB44", "#66CCEE", "#AA3377", "#BBBBBB"],
        ["muted"] = ["#332288", "#88CCEE", "#44AA99", "#117733", "#999933", "#DDCC77", "#CC6677", "#882255", "#AA4499"],
        ["pastel"] = ["#FBB4AE", "#B3CDE3", "#CCEBC5", "#DECBE4", "#FED9A6", "#FFFFCC", "#E5D8BD", "#FDDAEC"],
        ["gray"] = ["#222222", "#555555", "#888888", "#AAAAAA", "#CCCCCC"],
    };

    public static readonly IReadOnlyDictionary<string, string[]> Ramps = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["viridis"] = ["#440154", "#3B528B", "#21918C", "#5EC962", "#FDE725"],
        ["blues"] = ["#F7FBFF", "#C6DBEF", "#6BAED6", "#2171B5", "#08306B"],
        ["greens"] = ["#F7FCF5", "#C7E9C0", "#74C476", "#238B45", "#00441B"],
        ["heat"] = ["#FFFFB2", "#FECC5C", "#FD8D3C", "#F03B20", "#BD0026"],
        ["diverging"] = ["#2166AC", "#67A9CF", "#F7F7F7", "#EF8A62", "#B2182B"],
    };

    public static readonly IReadOnlyDictionary<string, ChartStyle> Themes = new Dictionary<string, ChartStyle>(StringComparer.OrdinalIgnoreCase)
    {
        ["minimal"] = new() { GridLines = false },
        ["paper"] = new() { Background = "#FBF8F1", Ink = "#2B2B2B", Grid = "#E6E0D4", Font = "Georgia, 'Times New Roman', serif" },
        ["night"] = new() { Background = "#0F172A", Ink = "#E2E8F0", Grid = "#1E293B", Muted = "#334155", Palette = Palettes["bright"] },
        ["contrast"] = new() { Background = "#FFFFFF", Ink = "#000000", Grid = "#BBBBBB", Palette = Palettes["okabe-ito"] },
        ["print"] = new() { Background = "#FFFFFF", Ink = "#000000", Grid = "#DDDDDD", Palette = Palettes["gray"], Ramp = ["#F0F0F0", "#000000"] },
    };

    public static void Register(IPluginRegistry registry)
    {
        registry.AddChartFunction(new PluginChartFunction("annotate", ["x", "y", "text"], Annotate));
        registry.AddChartFunction(new PluginChartFunction("highlight", ["values"], Highlight));
        registry.AddChartFunction(new PluginChartFunction("palette", ["colors?", "ramp?"], Palette));
        registry.AddChartFunction(new PluginChartFunction("theme", ["name"], Theme));
        registry.AddChartFunction(new PluginChartFunction("legend", ["position"], Legend));
        registry.AddChartFunction(new PluginChartFunction("axis", ["axis", "format?", "prefix?", "suffix?", "places?"], Axis));
        registry.AddChartFunction(new PluginChartFunction("animate", ["by", "seconds?"], Animate));
    }

    /// <summary><c>charts.annotate(x, y, text)</c>: a note at a point, with a dot under it.</summary>
    public static ChartChange Annotate(SinewChart chart, IReadOnlyList<object?> arguments)
    {
        object? x = Arg(arguments, 0) ?? throw new SinewPluginException("annotate needs x, the point's place along the x axis");
        object? y = Arg(arguments, 1) ?? throw new SinewPluginException("annotate needs y, the point's place along the y axis");
        string text = Arg(arguments, 2) as string ?? throw new SinewPluginException("annotate needs the note's text, such as \"launch\"");
        var columns = new List<SinewColumn> { ColumnFor("x", x), ColumnFor("y", y), new("label", "text") };
        var table = new SinewTable(columns, [new object?[] { x, y, text }]);
        var encodings = new Dictionary<string, string> { ["x"] = "x", ["y"] = "y" };
        return new ChartChange
        {
            Layers =
            [
                new MarkLayer("points", table, encodings, new Dictionary<string, object?> { ["color"] = "#222222" }),
                new MarkLayer("text", table, new Dictionary<string, string>(encodings) { ["label"] = "label" }),
            ],
        };
    }

    /// <summary><c>charts.highlight(value or [values])</c>: keeps the rows whose x, colour or label is one of the values, and greys the rest.</summary>
    public static ChartChange Highlight(SinewChart chart, IReadOnlyList<object?> arguments)
    {
        var wanted = Arg(arguments, 0) switch
        {
            null => throw new SinewPluginException("highlight needs a value or a list of values to keep, such as \"North\""),
            IEnumerable<object?> list when Arg(arguments, 0) is not string => list.Select(Values.Key).ToHashSet(StringComparer.Ordinal),
            var one => [Values.Key(one)],
        };
        var channels = new[] { "x", "y", "color", "label", "facet" }
            .Select(name => chart.Channels.Columns.ToList().FindIndex(c => c.Name == name))
            .Where(i => i >= 0)
            .ToList();
        var rows = new List<int>();
        for (int r = 0; r < chart.Channels.Rows.Count; r++)
        {
            var row = chart.Channels.Rows[r];
            if (channels.Any(i => i < row.Count && wanted.Contains(Values.Key(row[i]))))
            {
                rows.Add(r);
            }
        }

        if (rows.Count == 0)
        {
            throw new SinewPluginException("no row has an x, y, colour or label equal to that; highlight compares with what the chart shows");
        }

        return new ChartChange { Highlight = rows };
    }

    /// <summary><c>charts.palette("okabe-ito")</c>, <c>charts.palette(["#123456", "teal"])</c> or <c>charts.palette(ramp: "viridis")</c>.</summary>
    public static ChartChange Palette(SinewChart chart, IReadOnlyList<object?> arguments)
    {
        string[]? palette = null, ramp = null;
        switch (Arg(arguments, 0))
        {
            case null:
                break;
            case string name when Palettes.TryGetValue(name, out var named):
                palette = named;
                break;
            case string name when Ramps.TryGetValue(name, out var namedRamp):
                ramp = namedRamp;
                break;
            case string name:
                throw new SinewPluginException($"there is no palette '{name}'; the palettes are {string.Join(", ", Palettes.Keys)}, and the ramps {string.Join(", ", Ramps.Keys)}");
            case IEnumerable<object?> list:
                palette = Colors(list, "colors");
                break;
            default:
                throw new SinewPluginException("colors must be a palette's name or a list of colours");
        }

        switch (Arg(arguments, 1))
        {
            case null:
                break;
            case string name when Ramps.TryGetValue(name, out var namedRamp):
                ramp = namedRamp;
                break;
            case string name:
                throw new SinewPluginException($"there is no ramp '{name}'; the ramps are {string.Join(", ", Ramps.Keys)}");
            case IEnumerable<object?> list:
                ramp = Colors(list, "ramp");
                if (ramp.Length < 2)
                {
                    throw new SinewPluginException("a ramp needs at least two colours, from least to most");
                }

                break;
            default:
                throw new SinewPluginException("ramp must be a ramp's name or a list of colours");
        }

        if (palette is null && ramp is null)
        {
            throw new SinewPluginException("palette needs colours: a palette's name, a list of colours, or ramp:");
        }

        return new ChartChange { Style = new ChartStyle { Palette = palette, Ramp = ramp } };
    }

    /// <summary><c>charts.theme("minimal")</c>: a set of colours, gridlines and font.</summary>
    public static ChartChange Theme(SinewChart chart, IReadOnlyList<object?> arguments)
    {
        string name = Arg(arguments, 0) as string ?? throw new SinewPluginException($"theme needs a name: {string.Join(", ", Themes.Keys)}");
        return Themes.TryGetValue(name, out var style)
            ? new ChartChange { Style = style }
            : throw new SinewPluginException($"there is no theme '{name}'; the themes are {string.Join(", ", Themes.Keys)}");
    }

    /// <summary><c>charts.legend("bottom")</c>: the legend at the top, at the bottom, or none.</summary>
    public static ChartChange Legend(SinewChart chart, IReadOnlyList<object?> arguments) => Arg(arguments, 0) switch
    {
        "top" or "bottom" or "none" => new ChartChange { Style = new ChartStyle { Legend = (string)Arg(arguments, 0)! } },
        false => new ChartChange { Style = new ChartStyle { Legend = "none" } },
        _ => throw new SinewPluginException("legend must be \"top\", \"bottom\" or \"none\""),
    };

    /// <summary><c>charts.axis("y", format: "percent")</c>: how an axis's numbers read, with a prefix, suffix or number of places.</summary>
    public static ChartChange Axis(SinewChart chart, IReadOnlyList<object?> arguments)
    {
        string axis = Arg(arguments, 0) switch
        {
            "x" or "y" or "both" => (string)Arg(arguments, 0)!,
            _ => throw new SinewPluginException("axis must be \"x\", \"y\" or \"both\""),
        };
        string? format = Arg(arguments, 1) switch
        {
            null => null,
            "number" or "percent" or "compact" or "plain" or "currency" => (string)Arg(arguments, 1)!,
            _ => throw new SinewPluginException("format must be \"number\", \"percent\", \"compact\", \"plain\" or \"currency\""),
        };
        string? prefix = Text(Arg(arguments, 2), "prefix");
        string? suffix = Text(Arg(arguments, 3), "suffix");
        int? places = Arg(arguments, 4) switch
        {
            null => null,
            var p when Values.ToDouble(p) is double d && d >= 0 && d <= 10 && d == Math.Floor(d) => (int)d,
            _ => throw new SinewPluginException("places must be a whole number from 0 to 10"),
        };
        if (format is null && prefix is null && suffix is null && places is null)
        {
            throw new SinewPluginException("axis needs format:, prefix:, suffix: or places:");
        }

        bool x = axis is "x" or "both", y = axis is "y" or "both";
        return new ChartChange
        {
            Style = new ChartStyle
            {
                XFormat = x ? format : null,
                XPrefix = x ? prefix : null,
                XSuffix = x ? suffix : null,
                XPlaces = x ? places : null,
                YFormat = y ? format : null,
                YPrefix = y ? prefix : null,
                YSuffix = y ? suffix : null,
                YPlaces = y ? places : null,
            },
        };
    }

    /// <summary><c>charts.animate("year")</c>: one frame per value of a column, on the same axes, played in a loop in SVG and HTML.</summary>
    public static ChartChange Animate(SinewChart chart, IReadOnlyList<object?> arguments)
    {
        string by = Arg(arguments, 0) as string ?? throw new SinewPluginException("animate needs the name of the column to animate by, as text: charts.animate(\"year\")");
        if (!chart.Table.Columns.Any(c => c.Name == by))
        {
            throw new SinewPluginException($"the chart's table has no column '{by}'; it has {string.Join(", ", chart.Table.Columns.Select(c => c.Name))}");
        }

        double? seconds = Arg(arguments, 1) switch
        {
            null => null,
            var s when Values.ToDouble(s) is double d && d >= 0.05 && d <= 60 => d,
            _ => throw new SinewPluginException("seconds must be a number from 0.05 to 60, how long each frame shows"),
        };
        return new ChartChange { Frames = by, FrameSeconds = seconds };
    }

    private static object? Arg(IReadOnlyList<object?> arguments, int index) => index < arguments.Count ? arguments[index] : null;

    private static string? Text(object? value, string name) => value switch
    {
        null => null,
        string s => s,
        _ => throw new SinewPluginException($"{name} must be text, such as \"$\""),
    };

    private static string[] Colors(IEnumerable<object?> list, string name)
    {
        var colors = list.Select(c => c as string ?? throw new SinewPluginException($"{name} must be a list of colours, such as [\"#1f77b4\", \"orange\"]")).ToArray();
        return colors.Length > 0 ? colors : throw new SinewPluginException($"{name} needs at least one colour");
    }

    private static SinewColumn ColumnFor(string name, object? value) => value switch
    {
        DateOnly => new(name, "date"),
        DateTime => new(name, "datetime"),
        double => new(name, "float"),
        SinewQuantity q => new(name, "number", q.Unit),
        decimal or int or long => new(name, "number"),
        _ => new(name, "text"),
    };
}
