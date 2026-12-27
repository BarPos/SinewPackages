using System.Globalization;
using System.Text.RegularExpressions;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>What the horizontal places of a plot are: names in a row, days, or numbers.</summary>
public enum PlotAxis
{
    Categories,
    Days,
    Numbers,
}

/// <summary>One line, set of bars, area or set of points of a plot.</summary>
/// <param name="Mark">line, bars, area or points.</param>
/// <param name="Name">The series' name, or the value axis's title when the chart has no series.</param>
/// <param name="Color">RRGGBB.</param>
/// <param name="Values">One value per place of the plot, null where the series has none.</param>
public sealed record PlotSeries(string Mark, string Name, string Color, IReadOnlyList<double?> Values)
{
    /// <summary>Whether a line has a dot at each value.</summary>
    public bool Dots { get; set; }

    /// <summary>Whether the values stand on top of the series before it.</summary>
    public bool Stacked { get; init; }
}

/// <summary>
/// A chart as the plain data an office program's own charts are made of. Sinew's charts can do more than those, so
/// <see cref="Read"/> gives null for a chart that would look or mean something else there, which then stays a picture.
/// </summary>
public sealed partial class ChartPlot
{
    /// <summary>More values than this stay a picture: Word gets slow, and nobody edits them by hand.</summary>
    private const int MaxValues = 5000;

    private static readonly string[] Names = ["blue", "orange", "aqua", "yellow", "magenta", "green", "violet", "red"];
    private static readonly string[] Light = ["257DE0", "F47230", "00B894", "F2A600", "EE7FAC", "008A17", "6A4CE2", "EC4647"];
    private static readonly string[] Dark = ["338CED", "E76624", "00A888", "D28E05", "E24D8B", "0AAC23", "9887EF", "EB6263"];

    /// <summary>Channels an office program's line, bars, area or points have nothing for.</summary>
    private static readonly string[] Unknown = ["size", "fill", "ymin", "ymax", "x2", "y2", "width", "height", "group", "dx", "dy", "opacity"];

    private readonly string[] palette;

    private ChartPlot(SinewChart chart)
    {
        var style = chart.Style;
        bool dark = chart.Theme == "dark";
        string[] own = dark ? Dark : Light;
        Muted = Hex(style?.Muted, own, "666666") ?? (dark ? "9C9C9C" : "666666");
        Ink = Hex(style?.Ink, own, Muted) ?? (dark ? "EFEFEF" : "191919");
        Grid = Hex(style?.Grid, own, Muted) ?? (dark ? "303030" : "E7E7E7");
        Axis = Hex(style?.Grid, own, Muted) ?? (dark ? "474747" : "C2C2C2");
        Other = dark ? "6B6B6B" : "A3A3A3";
        Background = Hex(style?.Background, own, Muted) ?? (dark ? "191919" : null);
        string[] colors = [.. (style?.Palette ?? []).Select(c => Hex(c, own, Muted)).OfType<string>()];
        palette = colors.Length > 0 ? colors : own;
        GridLines = style?.GridLines != false;
        Legend = style?.Legend ?? "top";
        Title = chart.Title;
        Subtitle = chart.Subtitle;
        LogX = chart.XScale == "log";
        LogY = chart.YScale == "log";
    }

    public string? Title { get; }

    public string? Subtitle { get; }

    /// <summary>The titles of the category (or horizontal) axis and of the value axis; empty for none.</summary>
    public string PlaceTitle { get; private set; } = "";

    public string ValueTitle { get; private set; } = "";

    public PlotAxis Places { get; private set; }

    /// <summary>Whether bars run to the right from categories at the left.</summary>
    public bool Horizontal { get; private set; }

    /// <summary>The categories, or none.</summary>
    public IReadOnlyList<string> Categories { get; private set; } = [];

    /// <summary>The days, when the places are days, or the numbers of a number axis are.</summary>
    public IReadOnlyList<DateOnly> Days { get; private set; } = [];

    /// <summary>Where the values stand on a number axis, from low to high; one can come more than once.</summary>
    public IReadOnlyList<double> Numbers { get; private set; } = [];

    /// <summary>How many places the plot has.</summary>
    public int Count => Places switch { PlotAxis.Categories => Categories.Count, PlotAxis.Days => Days.Count, _ => Numbers.Count };

    /// <summary>Whether the numbers of a number axis are dates, counted as a workbook counts them.</summary>
    public bool DateNumbers { get; private set; }

    public IReadOnlyList<PlotSeries> Series { get; private set; } = [];

    public bool LogX { get; }

    public bool LogY { get; }

    /// <summary>The number format of the place axis (for days and numbers) and of the value axis, as in a workbook.</summary>
    public string PlaceFormat { get; private set; } = "General";

    public string ValueFormat { get; private set; } = "General";

    /// <summary>The number format of the value at the end of each bar, or null for none.</summary>
    public string? LabelFormat { get; private set; }

    /// <summary>top, bottom or none.</summary>
    public string Legend { get; }

    /// <summary>Whether there is more than one series to name.</summary>
    public bool HasLegend => Legend != "none" && Series.Select(s => s.Name).Distinct().Count() > 1;

    public bool GridLines { get; }

    public string Ink { get; }

    public string Muted { get; }

    public string Grid { get; }

    public string Axis { get; }

    private string Other { get; }

    /// <summary>The colour behind the chart, or null for the page's.</summary>
    public string? Background { get; }

    /// <summary>A row of a layer: where it stands, its value, and its series, if any.</summary>
    private sealed record Item(object Place, object Value, string? Series);

    private sealed record Layer(string Mark, bool Stacked, string? Color, List<Item> Items);

    public static ChartPlot? Read(SinewChart chart)
    {
        // a Sinew that does not say how the axes count also leaves out what else is special
        if (chart.XScale is null || chart.YScale is null || chart.Highlight is { Count: > 0 } || chart.Frames is not null || chart.Channels.Columns.Any(c => c.Name == "facet"))
        {
            return null;
        }

        var plot = new ChartPlot(chart);
        return plot.Fill(chart) ? plot : null;
    }

    private bool Fill(SinewChart chart)
    {
        // a layer without a colour takes that of the layer that has one, as Sinew draws it
        IReadOnlyList<ChartLayer> given = chart.Layers.Count > 0 ? chart.Layers
            : [new ChartLayer(DefaultMark(chart.Channels), chart.Channels, new Dictionary<string, object?>())];
        var shared = given.FirstOrDefault(l => Column(l.Rows, "color") is { } c && !IsOneColor(c))?.Rows;
        var rows = new List<(ChartLayer Layer, List<object?> X, List<object?> Y, List<object?>? Color)>();
        foreach (var layer in given)
        {
            if (layer.Mark is not ("line" or "bars" or "area" or "points") || Unknown.Any(c => Column(layer.Rows, c) is { } used && used.Any(v => v is not null))
                || Column(layer.Rows, "x") is not { } x || Column(layer.Rows, "y") is not { } y)
            {
                return false;
            }

            var color = Column(layer.Rows, "color") ?? (shared is not null && shared.Rows.Count == layer.Rows.Rows.Count ? Column(shared, "color") : null);
            rows.Add((layer, x, y, color));
        }

        bool bars = rows.Any(r => r.Layer.Mark == "bars");
        var allX = rows.SelectMany(r => r.X).Where(v => v is not null).Select(v => v!).ToList();
        var allY = rows.SelectMany(r => r.Y).Where(v => v is not null).Select(v => v!).ToList();
        if (allX.Count == 0 || allX.Count > MaxValues)
        {
            return false;
        }

        // Sinew counts months as dates; they reach plugins as text such as 2026-03
        bool months = allX.All(v => v is string s && Month().IsMatch(s));
        Horizontal = bars && !allY.All(IsNumber) && allX.All(IsNumber);
        if (Horizontal ? rows.Any(r => r.Layer.Mark != "bars") : !allY.All(IsNumber))
        {
            return false;
        }

        var layers = new List<Layer>();
        var seriesValues = new List<object>();
        foreach (var (layer, x, y, own) in rows)
        {
            var color = own;
            string? one = color is not null && IsOneColor(color) ? Hex((string)color.First(v => v is not null)!, Light, Muted) : null;
            if (one is not null && Array.IndexOf(Names, ((string)color!.First(v => v is not null)!).ToLowerInvariant()) is >= 0 and var hue)
            {
                one = hue < palette.Length ? palette[hue] : one;
            }

            if (one is not null)
            {
                color = null;
            }

            if (color is not null && color.Any(v => v is not null) && color.Where(v => v is not null).All(v => IsNumber(v!)))
            {
                return false; // a colour for each number: office charts colour by series only
            }

            bool stacked = Column(layer.Rows, "stack") is { } stack && stack.Any(v => v is true);
            var items = new List<Item>();
            for (int i = 0; i < x.Count; i++)
            {
                var (place, value) = Horizontal ? (y[i], x[i]) : (x[i], y[i]);
                if (place is null || value is null || (color is not null && color[i] is null))
                {
                    continue;
                }

                if (color is not null)
                {
                    seriesValues.Add(color[i]!);
                }

                items.Add(new Item(months ? DateOnly.ParseExact((string)place, "yyyy-MM", CultureInfo.InvariantCulture) : place, value, color is null ? null : Text(color[i]!)));
            }

            if (items.Count > 0)
            {
                layers.Add(new Layer(layer.Mark, stacked, one, items));
            }
        }

        if (layers.Count == 0 || layers.Count(l => l.Mark == "bars") > 1)
        {
            return false;
        }

        // series in the order they first appear; dates in their own order
        var names = (seriesValues.Count > 0 && seriesValues.All(IsTime) ? seriesValues.OrderBy(Serial) : seriesValues.AsEnumerable()).Select(Text).Distinct().ToList();
        var all = layers.SelectMany(l => l.Items).ToList();
        string placeChannel = Horizontal ? "y" : "x", valueChannel = Horizontal ? "x" : "y";
        PlaceTitle = AxisTitle(chart, placeChannel);
        ValueTitle = AxisTitle(chart, valueChannel);

        bool numbers = all.All(i => IsNumber(i.Place)), times = !numbers && all.All(i => IsTime(i.Place));
        bool wholeDays = times && all.All(i => i.Place is DateOnly || i.Place is DateTime { TimeOfDay.Ticks: 0 });
        bool Repeated(Layer l) => l.Items.GroupBy(i => (Text(i.Place), i.Series)).Any(g => g.Count() > 1);
        bool filled = layers.Any(l => l.Mark is "bars" or "area");
        if (times && all.Any(i => Serial(i.Place) < 61))
        {
            return false; // workbooks do not count the days before March 1900 rightly
        }

        if (!bars && (numbers || (times && (!wholeDays || layers.Any(Repeated)))))
        {
            // points anywhere on two number axes; an area there has no counterpart
            if (filled)
            {
                return false;
            }

            Places = PlotAxis.Numbers;
            DateNumbers = times;
            OnNumbers(layers, names);
        }
        else
        {
            if (layers.Any(Repeated) || LogX || (LogY && filled) || (layers.Any(l => l.Stacked) && all.Any(i => Number(i.Value) < 0) && layers.Any(l => l.Mark == "area")))
            {
                return false;
            }

            Places = times && !bars ? PlotAxis.Days : PlotAxis.Categories;
            OnPlaces(layers, names, sorted: times || numbers, months);
        }

        Formats(chart, bars, layers);
        return true;
    }

    /// <summary>Lines and points on two number axes. A series with several values at one number takes several places there.</summary>
    private void OnNumbers(List<Layer> layers, List<string> names)
    {
        var parts = layers.SelectMany(l => Split(l, names).Select(p => (l.Mark, p.Name, p.Color,
            Items: p.Items.GroupBy(i => Serial(i.Place)).SelectMany(g => g.Select((item, n) => (Place: (g.Key, n), Value: Number(item.Value)))).ToList()))).ToList();
        var places = parts.SelectMany(p => p.Items).Select(i => i.Place).Distinct().Order().ToList();
        var index = places.Select((p, i) => (p, i)).ToDictionary(p => p.p, p => p.i);
        Numbers = [.. places.Select(p => p.Key)];
        var series = new List<PlotSeries>();
        foreach (var (mark, name, color, items) in parts)
        {
            var values = new double?[places.Count];
            foreach (var (place, value) in items)
            {
                values[index[place]] = value;
            }

            Add(series, new PlotSeries(mark, name, color, values));
        }

        Series = series;
        if (DateNumbers)
        {
            Days = [.. layers.SelectMany(l => l.Items).Select(i => i.Place is DateTime t ? DateOnly.FromDateTime(t) : (DateOnly)i.Place).Distinct().Order()];
        }
    }

    /// <summary>Series that share their places: one value, or none, at each category or day.</summary>
    private void OnPlaces(List<Layer> layers, List<string> names, bool sorted, bool months)
    {
        var all = layers.SelectMany(l => l.Items).Select(i => i.Place);
        var places = (sorted ? all.OrderBy(Serial) : all).Select(p => (Key: Text(p), Place: p)).DistinctBy(p => p.Key).ToList();
        var index = places.Select((p, i) => (p.Key, i)).ToDictionary(p => p.Key, p => p.i);
        if (Places == PlotAxis.Days)
        {
            Days = [.. places.Select(p => p.Place is DateTime t ? DateOnly.FromDateTime(t) : (DateOnly)p.Place)];
        }
        else
        {
            Categories = [.. places.Select(p => months ? p.Key[..7] : p.Key)];
        }

        var series = new List<PlotSeries>();
        foreach (var layer in layers)
        {
            foreach (var (name, color, items) in Split(layer, names))
            {
                // a stacked area needs a value everywhere, and none counts as zero
                double?[] values = [.. places.Select(_ => layer.Mark == "area" && layer.Stacked ? 0d : (double?)null)];
                foreach (var item in items)
                {
                    values[index[Text(item.Place)]] = Number(item.Value);
                }

                Add(series, new PlotSeries(layer.Mark, name, color, values) { Stacked = layer.Stacked });
            }
        }

        Series = series;
    }

    /// <summary>Points drawn on the line through the same values are the line's own dots.</summary>
    private static void Add(List<PlotSeries> series, PlotSeries next)
    {
        if (next.Mark == "points" && series.Find(s => s.Mark == "line" && s.Name == next.Name && s.Color == next.Color && s.Values.SequenceEqual(next.Values)) is { } line)
        {
            line.Dots = true;
            return;
        }

        // one value makes no line, so Sinew draws a dot
        next.Dots = next.Mark == "points" || (next.Mark == "line" && next.Values.Count(v => v is not null) == 1);
        series.Add(next);
    }

    private IEnumerable<(string Name, string Color, List<Item> Items)> Split(Layer layer, List<string> names)
        => layer.Items.GroupBy(i => i.Series).OrderBy(g => g.Key is null ? -1 : names.IndexOf(g.Key)).Select(g => (
            g.Key ?? (ValueTitle.Length > 0 ? ValueTitle : "y"),
            g.Key is null ? layer.Color ?? palette[0] : names.IndexOf(g.Key) is var i && i < palette.Length ? palette[i] : Other,
            g.ToList()));

    private void Formats(SinewChart chart, bool bars, List<Layer> layers)
    {
        var s = chart.Style;
        var values = Series.SelectMany(p => p.Values).OfType<double>().ToList();
        if (Series.Any(p => p.Stacked))
        {
            // the axis reaches as far as the highest stack
            values.AddRange(Enumerable.Range(0, Count).Select(i => Series.Where(p => p.Stacked).Sum(p => p.Values[i] ?? 0)));
        }

        bool zero = Series.Any(p => p.Mark is "bars" or "area");
        ValueFormat = Horizontal ? NumberFormat(values, zero, s?.XFormat, s?.XPrefix, s?.XSuffix, s?.XPlaces, LogX)
            : NumberFormat(values, zero, s?.YFormat, s?.YPrefix, s?.YSuffix, s?.YPlaces, LogY);
        if (Places == PlotAxis.Days || DateNumbers)
        {
            int span = Days[^1].DayNumber - Days[0].DayNumber;
            PlaceFormat = Days.All(d => d is { Day: 1, Month: 1 }) && Days.Count > 1 ? "yyyy" : Days.All(d => d.Day == 1) ? "mmm yyyy"
                : span > 1500 ? "yyyy" : span > 120 ? "mmm yyyy" : span > 0 || !DateNumbers ? "d mmm" : "d mmm hh:mm";
        }
        else if (Places == PlotAxis.Numbers)
        {
            PlaceFormat = NumberFormat([.. Numbers], false, s?.XFormat, s?.XPrefix, s?.XSuffix, s?.XPlaces, LogX);
        }

        // Sinew writes each value on plain bars when there are few of them
        if (bars && layers.First(l => l.Mark == "bars") is { Stacked: false } only && only.Items.All(i => i.Series is null) && only.Items.Count <= 24)
        {
            int places = only.Items.Max(i => i.Value is decimal d ? Math.Min(4, (int)d.Scale) : i.Value is double ? (values.Max(Math.Abs) < 1 ? 4 : 2) : 0);
            LabelFormat = places == 0 ? "#,##0" : "#,##0." + new string('0', places);
        }
    }

    /// <summary>A workbook's number format that writes an axis's numbers as Sinew does.</summary>
    private static string NumberFormat(List<double> values, bool zero, string? format, string? prefix, string? suffix, int? places, bool log)
    {
        double most = values.Max(Math.Abs), range = values.Max() - values.Min();

        // about five steps, from zero unless the values are far from it
        double step = (!zero && range > 0 && range < most / 6 ? range : most) / 5;
        static int PlacesFor(double step) => step <= 0 || step >= 0.9 ? 0 : Math.Min(6, (int)Math.Ceiling(-Math.Log10(step) - 0.05));
        static string Fixed(string whole, int places) => places > 0 ? whole + "." + new string('0', places) : whole;
        static string Quoted(string? text) => string.IsNullOrEmpty(text) ? "" : "\"" + text.Replace("\"", "", StringComparison.Ordinal) + "\"";
        if (log && format is null && places is null)
        {
            return Quoted(prefix) + (most >= 10_000 ? "[>=1000000]0,,\"M\";[>=1000]0,\"K\";General" : "General") + (most >= 10_000 ? "" : Quoted(suffix));
        }

        string number, nought = "0";
        if (format == "percent")
        {
            number = Fixed("#,##0", places ?? PlacesFor(step * 100)) + "%";
            nought = "0%";
        }
        else if (format == "compact" || (format is null && places is null && most >= 10_000))
        {
            var (divide, unit) = most >= 1e12 ? (1e12, "T") : most >= 1e9 ? (1e9, "B") : most >= 1e6 ? (1e6, "M") : most >= 1e3 ? (1e3, "K") : (1, "");
            number = Fixed("0", places ?? PlacesFor(step / divide)) + new string(',', (int)Math.Round(Math.Log10(divide) / 3)) + Quoted(unit);
        }
        else
        {
            number = Fixed(format == "plain" ? "0" : "#,##0", places ?? (format == "currency" && step < 1 ? 2 : PlacesFor(step)));
            nought = number;
        }

        string before = Quoted(prefix), after = Quoted(suffix);
        return before.Length + after.Length == 0 && nought == number ? number : $"{before}{number}{after};-{before}{number}{after};{before}{nought}{after}";
    }

    /// <summary>The axis's title as Sinew writes it: a column's name with its unit, or what labels(…) says.</summary>
    private static string AxisTitle(SinewChart chart, string channel)
    {
        string title = chart.Titles.GetValueOrDefault(channel) ?? "";
        string? unit = chart.Channels.Columns.FirstOrDefault(c => c.Name == channel)?.Unit;
        return unit is not null && chart.Table.Columns.Any(c => c.Name == title) ? $"{title} ({unit})" : title;
    }

    private static string DefaultMark(SinewTable channels)
    {
        object? First(string name) => Column(channels, name)?.FirstOrDefault(v => v is not null);
        object? x = First("x"), y = First("y");
        bool time = x is not null && (IsTime(x) || (x is string s && Month().IsMatch(s)));
        return time && y is not null && IsNumber(y) ? "line" : (x is null || IsNumber(x) || time) && (y is null || IsNumber(y)) ? "points" : "bars";
    }

    private static List<object?>? Column(SinewTable table, string name)
    {
        for (int i = 0; i < table.Columns.Count; i++)
        {
            if (table.Columns[i].Name == name)
            {
                return [.. table.Rows.Select(r => r[i] is SinewQuantity q ? q.Value : r[i])];
            }
        }

        return null;
    }

    /// <summary>Whether a colour channel is a colour itself, as in <c>line(color: "red")</c>, and not a column of names.</summary>
    private static bool IsOneColor(List<object?> values)
        => values.FirstOrDefault(v => v is not null) is string first && values.All(v => v is null || Equals(v, first)) && Hex(first, Light, "") is not null;

    /// <summary>A colour as RRGGBB, or null when the text is none.</summary>
    private static string? Hex(string? color, string[] hues, string gray)
    {
        if (color is null)
        {
            return null;
        }

        string name = color.ToLowerInvariant();
        if (Array.IndexOf(Names, name) is >= 0 and var hue)
        {
            return hues[hue];
        }

        return name switch
        {
            "gray" or "grey" => gray,
            "black" => "191919",
            "white" => "FFFFFF",
            ['#', _, _, _] when name[1..].All(char.IsAsciiHexDigit) => string.Concat(name[1..].Select(c => $"{c}{c}")).ToUpperInvariant(),
            ['#', _, _, _, _, _, _] when name[1..].All(char.IsAsciiHexDigit) => name[1..].ToUpperInvariant(),
            _ => null,
        };
    }

    private static bool IsNumber(object value) => value is decimal or double or long or int;

    private static bool IsTime(object value) => value is DateOnly or DateTime;

    private static double Number(object value) => Convert.ToDouble(value, CultureInfo.InvariantCulture);

    /// <summary>A date as a workbook counts days, or a number.</summary>
    public static double Serial(object value) => value switch
    {
        DateOnly d => d.DayNumber - new DateOnly(1899, 12, 30).DayNumber,
        DateTime t => (t - new DateTime(1899, 12, 30)).TotalDays,
        _ => Number(value),
    };

    private static string Text(object value) => Content.Cell(value);

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$")]
    private static partial Regex Month();
}
