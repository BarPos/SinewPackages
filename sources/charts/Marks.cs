using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Charts;

/// <summary>What the marks share: reading options, keeping facets and colours, and making layers.</summary>
public abstract class ChartMark : IMark
{
    public abstract string Name { get; }

    public abstract IReadOnlyList<string> Channels { get; }

    protected abstract string[] Options { get; }

    public IReadOnlyList<MarkLayer> Expand(SinewTable rows, IReadOnlyDictionary<string, object?> options)
    {
        foreach (string key in options.Keys)
        {
            if (!Options.Contains(key))
            {
                throw new SinewPluginException(Options.Length == 0
                    ? $"{Name}() takes no option '{key}'"
                    : $"{Name}() has no option '{key}'; it takes {string.Join(", ", Options)}");
            }
        }

        return Draw(new Input(rows), options);
    }

    protected abstract IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options);

    protected double Number(IReadOnlyDictionary<string, object?> options, string name, double fallback, double min, double max)
    {
        if (!options.TryGetValue(name, out var value) || value is null)
        {
            return fallback;
        }

        return Values.ToDouble(value) is double d && d >= min && d <= max
            ? d
            : throw new SinewPluginException($"{name} must be a number from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}");
    }

    protected bool Flag(IReadOnlyDictionary<string, object?> options, string name, bool fallback) => options.GetValueOrDefault(name) switch
    {
        null => fallback,
        bool b => b,
        _ => throw new SinewPluginException($"{name} must be true or false"),
    };

    protected string Choice(IReadOnlyDictionary<string, object?> options, string name, string fallback, params string[] choices) => options.GetValueOrDefault(name) switch
    {
        null => fallback,
        string s when choices.Contains(s) => s,
        _ => throw new SinewPluginException($"{name} must be one of {string.Join(", ", choices.Select(c => $"\"{c}\""))}"),
    };

    protected static void NeedNumbers(Input input, params string[] channels)
    {
        foreach (string channel in channels)
        {
            if (!input.IsNumeric(channel))
            {
                throw new SinewPluginException($"{channel} must be a number column, not {input.Column(channel)?.Type ?? "missing"}");
            }
        }
    }

    protected static void NeedCategories(Input input, string channel)
    {
        if (input.IsNumeric(channel))
        {
            throw new SinewPluginException($"{channel} must be a category (text) column; to group numbers, turn them into text first");
        }
    }

    /// <summary>Adds the facet and colour columns the input has, so layers stay in their small multiple and colour.</summary>
    protected static Output Keep(Output output, Input input)
    {
        if (input.Has("facet"))
        {
            output.Like("facet", input.Column("facet"));
        }

        if (input.Has("color"))
        {
            output.Like("color", input.Column("color"));
        }

        return output;
    }

    /// <summary>A row ending with the facet and colour, when the input has them.</summary>
    protected static object?[] With(Input input, (object? Facet, object? Color) keys, params object?[] cells)
    {
        var row = new List<object?>(cells);
        if (input.Has("facet"))
        {
            row.Add(keys.Facet);
        }

        if (input.Has("color"))
        {
            row.Add(keys.Color);
        }

        return [.. row];
    }

    protected static MarkLayer Layer(string mark, Output data, Input input, Dictionary<string, string> encodings, Dictionary<string, object?>? constants = null)
    {
        if (input.Has("color") && !(constants?.ContainsKey("color") ?? false))
        {
            encodings["color"] = "color";
        }

        return new MarkLayer(mark, data.Table(), encodings, constants);
    }

    protected static double[] Sorted(Input input, IEnumerable<int> rows, string channel)
        => [.. rows.Select(r => input.Number(r, channel)).OfType<double>().Order()];

    /// <summary>Where each colour sits within a category's band, when colours share it: its offset and width.</summary>
    protected static Dictionary<string, (double Offset, double Width)> Dodge(Input input, double width)
    {
        var colors = input.Colors();
        double slot = width / colors.Count;
        var result = new Dictionary<string, (double, double)>(StringComparer.Ordinal);
        for (int i = 0; i < colors.Count; i++)
        {
            result[Values.Key(colors[i])] = ((-width / 2) + (slot * (i + 0.5)), slot);
        }

        return result;
    }
}

/// <summary><c>charts.box()</c>: quartiles as a box, the median as a line, whiskers to the furthest points within 1.5 boxes, and outliers as dots.</summary>
public sealed class BoxMark : ChartMark
{
    public override string Name => "box";

    public override IReadOnlyList<string> Channels => ["x", "y", "color?"];

    protected override string[] Options => ["whisker", "outliers", "width"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedCategories(input, "x");
        NeedNumbers(input, "y");
        double reach = Number(options, "whisker", 1.5, 0, 100);
        bool outliers = Flag(options, "outliers", true);
        double width = Number(options, "width", 0.7, 0.05, 1);
        var dodge = Dodge(input, width);
        var x = input.Column("x");
        var y = input.Column("y");

        var boxes = Keep(new Output().Like("x", x).Like("q1", y).Like("q3", y).Number("dx").Number("width"), input);
        var whiskers = Keep(new Output().Like("x", x).Like("y", y).Number("dx").Text("group"), input);
        var medians = new Output().Like("x", x).Like("median", y).Number("dx").Text("group");
        if (input.Has("facet"))
        {
            medians.Like("facet", input.Column("facet"));
        }

        var dots = Keep(new Output().Like("x", x).Like("y", y).Number("dx"), input);
        int id = 0;
        foreach (var group in input.Groups("facet", "x", "color"))
        {
            var values = Sorted(input, group.Rows, "y");
            if (values.Length == 0)
            {
                continue;
            }

            var keys = input.Keys(group.Rows[0]);
            object? category = input.Get(group.Rows[0], "x");
            var (offset, slot) = dodge[Values.Key(keys.Color)];
            double q1 = Stats.Quantile(values, 0.25), median = Stats.Quantile(values, 0.5), q3 = Stats.Quantile(values, 0.75);
            double iqr = q3 - q1;
            double low = values.Where(v => v >= q1 - (reach * iqr)).DefaultIfEmpty(q1).Min();
            double high = values.Where(v => v <= q3 + (reach * iqr)).DefaultIfEmpty(q3).Max();
            object? Y(double v) => Values.FromDouble(v, y);
            string g = (id++).ToString(CultureInfo.InvariantCulture);
            double cap = slot * 0.2;

            boxes.Row(With(input, keys, category, Y(q1), Y(q3), (decimal)offset, (decimal)(slot * 0.9)));
            whiskers.Row(With(input, keys, category, Y(q3), (decimal)offset, g + "u"));
            whiskers.Row(With(input, keys, category, Y(high), (decimal)offset, g + "u"));
            whiskers.Row(With(input, keys, category, Y(q1), (decimal)offset, g + "l"));
            whiskers.Row(With(input, keys, category, Y(low), (decimal)offset, g + "l"));
            whiskers.Row(With(input, keys, category, Y(high), (decimal)(offset - cap), g + "uc"));
            whiskers.Row(With(input, keys, category, Y(high), (decimal)(offset + cap), g + "uc"));
            whiskers.Row(With(input, keys, category, Y(low), (decimal)(offset - cap), g + "lc"));
            whiskers.Row(With(input, keys, category, Y(low), (decimal)(offset + cap), g + "lc"));
            var medianRow = new List<object?> { category, Y(median), (decimal)(offset - (slot * 0.45)), g };
            var medianEnd = new List<object?> { category, Y(median), (decimal)(offset + (slot * 0.45)), g };
            if (input.Has("facet"))
            {
                medianRow.Add(keys.Facet);
                medianEnd.Add(keys.Facet);
            }

            medians.Row([.. medianRow]);
            medians.Row([.. medianEnd]);
            if (outliers)
            {
                foreach (double v in values.Where(v => v < low || v > high))
                {
                    dots.Row(With(input, keys, category, Y(v), (decimal)offset));
                }
            }
        }

        var layers = new List<MarkLayer>
        {
            Layer("line", whiskers, input, new() { ["x"] = "x", ["y"] = "y", ["dx"] = "dx", ["group"] = "group" }),
            Layer("rect", boxes, input, new() { ["x"] = "x", ["y"] = "q1", ["y2"] = "q3", ["dx"] = "dx", ["width"] = "width" }),
            new MarkLayer("line", medians.Table(), new Dictionary<string, string> { ["x"] = "x", ["y"] = "median", ["dx"] = "dx", ["group"] = "group" },
                new Dictionary<string, object?> { ["color"] = "white" }),
        };
        if (dots.Count > 0)
        {
            layers.Add(Layer("points", dots, input, new() { ["x"] = "x", ["y"] = "y", ["dx"] = "dx" }));
        }

        return layers;
    }
}

/// <summary><c>charts.violin()</c>: the shape of each category's values, as a mirrored density, with the median.</summary>
public sealed class ViolinMark : ChartMark
{
    public override string Name => "violin";

    public override IReadOnlyList<string> Channels => ["x", "y", "color?"];

    protected override string[] Options => ["adjust", "width", "median"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedCategories(input, "x");
        NeedNumbers(input, "y");
        double adjust = Number(options, "adjust", 1, 0.05, 20);
        double width = Number(options, "width", 0.8, 0.05, 1);
        bool showMedian = Flag(options, "median", true);
        var dodge = Dodge(input, width);
        var x = input.Column("x");
        var y = input.Column("y");

        var curves = new List<(Group Group, double[] Values, List<(double Y, double Density)> Density)>();
        foreach (var group in input.Groups("facet", "x", "color"))
        {
            var values = Sorted(input, group.Rows, "y");
            if (values.Length == 0)
            {
                continue;
            }

            double bandwidth = Stats.Bandwidth(values, adjust);
            var density = values[0] == values[^1]
                ? [(values[0], 1.0)]
                : Stats.Density(values, bandwidth, values[0], values[^1], 64);
            curves.Add((group, values, density));
        }

        double peak = curves.SelectMany(c => c.Density).Select(d => d.Density).DefaultIfEmpty(1).Max();
        var shapes = Keep(new Output().Like("x", x).Like("y", y).Number("dx").Text("group"), input);
        var medians = new Output().Like("x", x).Like("median", y).Number("dx").Text("group");
        if (input.Has("facet"))
        {
            medians.Like("facet", input.Column("facet"));
        }

        int id = 0;
        foreach (var (group, values, density) in curves)
        {
            var keys = input.Keys(group.Rows[0]);
            object? category = input.Get(group.Rows[0], "x");
            var (offset, slot) = dodge[Values.Key(keys.Color)];
            double scale = slot * 0.48 / peak;
            string g = (id++).ToString(CultureInfo.InvariantCulture);
            foreach (var (v, d) in density)
            {
                shapes.Row(With(input, keys, category, Values.FromDouble(v, y), (decimal)(offset + (d * scale)), g));
            }

            for (int i = density.Count - 1; i >= 0; i--)
            {
                shapes.Row(With(input, keys, category, Values.FromDouble(density[i].Y, y), (decimal)(offset - (density[i].Density * scale)), g));
            }

            double median = Stats.Quantile(values, 0.5);
            double reachAtMedian = density.OrderBy(p => Math.Abs(p.Y - median)).First().Density * scale;
            foreach (double side in new[] { -1.0, 1.0 })
            {
                var row = new List<object?> { category, Values.FromDouble(median, y), (decimal)(offset + (side * reachAtMedian)), g };
                if (input.Has("facet"))
                {
                    row.Add(keys.Facet);
                }

                medians.Row([.. row]);
            }
        }

        var layers = new List<MarkLayer> { Layer("shape", shapes, input, new() { ["x"] = "x", ["y"] = "y", ["dx"] = "dx", ["group"] = "group" }) };
        if (showMedian)
        {
            layers.Add(new MarkLayer("line", medians.Table(), new Dictionary<string, string> { ["x"] = "x", ["y"] = "median", ["dx"] = "dx", ["group"] = "group" },
                new Dictionary<string, object?> { ["color"] = "white" }));
        }

        return layers;
    }
}

/// <summary><c>charts.density()</c>: a smooth curve of how a number column's values spread, one per colour.</summary>
public sealed class DensityMark : ChartMark
{
    public override string Name => "density";

    public override IReadOnlyList<string> Channels => ["x", "y?", "color?"];

    protected override string[] Options => ["adjust", "fill", "ridge", "overlap"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "x");
        double adjust = Number(options, "adjust", 1, 0.05, 20);
        bool fill = Flag(options, "fill", false);
        if (Flag(options, "ridge", false) || input.Has("y"))
        {
            return Ridges(input, adjust, Number(options, "overlap", 1.5, 0.2, 5));
        }

        var x = Values.AsDateTime(input.Column("x"));
        var curves = Keep(new Output().Like("x", x).Add(new SinewColumn("density", "float")).Text("group"), input);
        int id = 0;
        foreach (var group in input.Groups("facet", "color"))
        {
            var values = Sorted(input, group.Rows, "x");
            if (values.Length < 2)
            {
                continue;
            }

            var keys = input.Keys(group.Rows[0]);
            double bandwidth = Stats.Bandwidth(values, adjust);
            string g = (id++).ToString(CultureInfo.InvariantCulture);
            var density = Stats.Density(values, bandwidth, values[0] - (2 * bandwidth), values[^1] + (2 * bandwidth), 128);
            if (fill)
            {
                curves.Row(With(input, keys, Values.FromDouble(density[0].X, x), 0.0, g));
            }

            foreach (var (v, d) in density)
            {
                curves.Row(With(input, keys, Values.FromDouble(v, x), d, g));
            }

            if (fill)
            {
                curves.Row(With(input, keys, Values.FromDouble(density[^1].X, x), 0.0, g));
            }
        }

        var encodings = new Dictionary<string, string> { ["x"] = "x", ["y"] = "density", ["group"] = "group" };
        return fill
            ? [Layer("shape", curves, input, encodings, new() { ["opacity"] = 0.35m })]
            : [Layer("line", curves, input, encodings)];
    }

    /// <summary>Ridgelines: one filled curve per category of y, each in its own row, overlapping the row above.</summary>
    private static IReadOnlyList<MarkLayer> Ridges(Input input, double adjust, double overlap)
    {
        if (!input.Has("y"))
        {
            throw new SinewPluginException("ridge: true needs a category column on y, one ridge per category: chart(t, x: score, y: team)");
        }

        NeedCategories(input, "y");
        var x = Values.AsDateTime(input.Column("x"));
        var curves = new List<(Group Group, List<(double X, double Density)> Density)>();
        foreach (var group in input.Groups("facet", "y", "color"))
        {
            var values = Sorted(input, group.Rows, "x");
            if (values.Length < 2)
            {
                continue;
            }

            double bandwidth = Stats.Bandwidth(values, adjust);
            curves.Add((group, Stats.Density(values, bandwidth, values[0] - (2 * bandwidth), values[^1] + (2 * bandwidth), 128)));
        }

        double peak = curves.SelectMany(c => c.Density).Select(d => d.Density).DefaultIfEmpty(1).Max();
        var shapes = Keep(new Output().Like("x", x).Like("y", input.Column("y")).Number("dy").Text("group"), input);
        int id = 0;
        foreach (var (group, density) in curves)
        {
            var keys = input.Keys(group.Rows[0]);
            object? category = input.Get(group.Rows[0], "y");
            string g = (id++).ToString(CultureInfo.InvariantCulture);
            const decimal Baseline = 0.45m;
            shapes.Row(With(input, keys, Values.FromDouble(density[0].X, x), category, Baseline, g));
            foreach (var (v, d) in density)
            {
                var dy = Baseline - (decimal)Math.Round(d / peak * overlap, 6);
                shapes.Row(With(input, keys, Values.FromDouble(v, x), category, dy, g));
            }

            shapes.Row(With(input, keys, Values.FromDouble(density[^1].X, x), category, Baseline, g));
        }

        var encodings = new Dictionary<string, string> { ["x"] = "x", ["y"] = "y", ["dy"] = "dy", ["group"] = "group" };
        return [Layer("shape", shapes, input, encodings, new() { ["opacity"] = 0.8m })];
    }
}

/// <summary><c>charts.smooth()</c>: a fitted trend, straight or local (loess), with its 95% confidence band.</summary>
public sealed class SmoothMark : ChartMark
{
    public override string Name => "smooth";

    public override IReadOnlyList<string> Channels => ["x", "y", "color?"];

    protected override string[] Options => ["method", "span", "band"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "x", "y");
        string method = Choice(options, "method", "linear", "linear", "loess");
        double span = Number(options, "span", 0.75, 0.1, 1);
        bool band = Flag(options, "band", true);
        var x = Values.AsDateTime(input.Column("x"));
        var y = input.Column("y");
        var lines = Keep(new Output().Like("x", x).Like("y", y).Text("group"), input);
        var bands = Keep(new Output().Like("x", x).Like("y", y).Text("group"), input);
        int id = 0;
        foreach (var group in input.Groups("facet", "color"))
        {
            var points = group.Rows.Select(r => (X: input.Number(r, "x"), Y: input.Number(r, "y")))
                .Where(p => p.X is not null && p.Y is not null).Select(p => (p.X!.Value, p.Y!.Value)).ToList();
            if (points.Count < 2)
            {
                continue;
            }

            var keys = input.Keys(group.Rows[0]);
            double from = points.Min(p => p.Item1), to = points.Max(p => p.Item1);
            var fit = method == "loess" ? Stats.Loess(points, span, from, to) : Stats.Linear(points, from, to);
            string g = (id++).ToString(CultureInfo.InvariantCulture);
            foreach (var p in fit)
            {
                lines.Row(With(input, keys, Values.FromDouble(p.X, x), Values.FromDouble(p.Y, y), g));
                bands.Row(With(input, keys, Values.FromDouble(p.X, x), Values.FromDouble(p.High, y), g));
            }

            for (int i = fit.Count - 1; i >= 0; i--)
            {
                bands.Row(With(input, keys, Values.FromDouble(fit[i].X, x), Values.FromDouble(fit[i].Low, y), g));
            }
        }

        var layers = new List<MarkLayer>();
        if (band)
        {
            layers.Add(Layer("shape", bands, input, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group" }, new() { ["opacity"] = 0.2m }));
        }

        layers.Add(Layer("line", lines, input, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group" }));
        return layers;
    }
}

/// <summary><c>charts.band(ymin:, ymax:)</c>: a shaded range between two columns along x, such as a forecast interval.</summary>
public sealed class BandMark : ChartMark
{
    public override string Name => "band";

    public override IReadOnlyList<string> Channels => ["x", "ymin", "ymax", "color?"];

    protected override string[] Options => ["opacity"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "ymin", "ymax");
        double opacity = Number(options, "opacity", 0.25, 0, 1);
        var x = input.Column("x");
        var y = input.Column("ymin");
        var shape = Keep(new Output().Like("x", x).Like("y", y).Text("group"), input);
        int id = 0;
        foreach (var group in input.Groups("facet", "color"))
        {
            var keys = input.Keys(group.Rows[0]);
            var rows = input.IsNumeric("x") ? group.Rows.OrderBy(r => input.Number(r, "x") ?? double.NaN).ToList() : group.Rows;
            string g = (id++).ToString(CultureInfo.InvariantCulture);
            foreach (int r in rows)
            {
                shape.Row(With(input, keys, input.Get(r, "x"), input.Get(r, "ymax"), g));
            }

            for (int i = rows.Count - 1; i >= 0; i--)
            {
                shape.Row(With(input, keys, input.Get(rows[i], "x"), input.Get(rows[i], "ymin"), g));
            }
        }

        return [Layer("shape", shape, input, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group" }, new() { ["opacity"] = (decimal)opacity })];
    }
}

/// <summary><c>charts.candles()</c> and <c>charts.ohlc()</c>: prices with their open, high, low and close.</summary>
public sealed class CandlesMark(bool bars) : ChartMark
{
    public override string Name => bars ? "ohlc" : "candles";

    public override IReadOnlyList<string> Channels => ["x", "open", "high", "low", "close"];

    protected override string[] Options => ["up", "down", "width"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "open", "high", "low", "close");
        string up = Color(options, "up", "green");
        string down = Color(options, "down", "red");
        double share = Number(options, "width", 0.7, 0.05, 1);
        bool band = !input.IsNumeric("x");
        var x = band ? input.Column("x") : Values.AsDateTime(input.Column("x"));
        var price = input.Column("close");

        // on a time axis, a candle is a share of the smallest gap between days
        double gap = 1;
        if (!band)
        {
            var xs = Enumerable.Range(0, input.Count).Select(r => input.Number(r, "x")).OfType<double>().Distinct().Order().ToList();
            gap = xs.Count < 2 ? 1 : xs.Zip(xs.Skip(1), (a, b) => b - a).Where(d => d > 0).DefaultIfEmpty(1).Min();
        }

        double half = share * gap / 2;
        var layers = new List<MarkLayer>();
        foreach (bool rising in new[] { true, false })
        {
            var wicks = Keep(new Output().Like("x", x).Like("price", price).Number("dx").Text("group"), input);
            var bodies = Keep(new Output().Like("x", x).Like("x2", x).Like("price", price).Like("price2", price).Number("width"), input);
            for (int r = 0; r < input.Count; r++)
            {
                if (input.Number(r, "open") is not double open || input.Number(r, "close") is not double close || input.Get(r, "x") is not { } at)
                {
                    continue;
                }

                if ((close >= open) != rising)
                {
                    continue;
                }

                var keys = input.Keys(r);
                string g = r.ToString(CultureInfo.InvariantCulture);
                object? Shift(double days) => band ? at : Values.FromDouble((input.Number(r, "x") ?? 0) + days, x);
                decimal dx(double share) => band ? (decimal)share : 0m;
                wicks.Row(With(input, keys, Shift(0), input.Get(r, "low"), 0m, g + "w"));
                wicks.Row(With(input, keys, Shift(0), input.Get(r, "high"), 0m, g + "w"));
                if (bars)
                {
                    // a tick to the left at the open and to the right at the close
                    wicks.Row(With(input, keys, Shift(-half), input.Get(r, "open"), dx(-share / 2), g + "o"));
                    wicks.Row(With(input, keys, Shift(0), input.Get(r, "open"), 0m, g + "o"));
                    wicks.Row(With(input, keys, Shift(0), input.Get(r, "close"), 0m, g + "c"));
                    wicks.Row(With(input, keys, Shift(half), input.Get(r, "close"), dx(share / 2), g + "c"));
                }
                else
                {
                    bodies.Row(With(input, keys, Shift(-half), Shift(half), input.Get(r, "open"), input.Get(r, "close"), (decimal)share));
                }
            }

            var color = new Dictionary<string, object?> { ["color"] = rising ? up : down };
            if (wicks.Count > 0)
            {
                layers.Add(new MarkLayer("line", wicks.Table(), new Dictionary<string, string> { ["x"] = "x", ["y"] = "price", ["dx"] = "dx", ["group"] = "group" }, color));
            }

            if (bodies.Count > 0)
            {
                var encodings = band
                    ? new Dictionary<string, string> { ["x"] = "x", ["y"] = "price", ["y2"] = "price2", ["width"] = "width" }
                    : new Dictionary<string, string> { ["x"] = "x", ["x2"] = "x2", ["y"] = "price", ["y2"] = "price2" };
                layers.Add(new MarkLayer("rect", bodies.Table(), encodings, new Dictionary<string, object?> { ["color"] = rising ? up : down, ["opacity"] = 1m }));
            }
        }

        return layers;
    }

    private static string Color(IReadOnlyDictionary<string, object?> options, string name, string fallback) => options.GetValueOrDefault(name) switch
    {
        null => fallback,
        string s => s,
        _ => throw new SinewPluginException($"{name} must be a colour, such as \"green\" or \"#008a17\""),
    };
}

/// <summary><c>charts.waterfall()</c>: how a total builds up from changes, with a bar for the running total at the end.</summary>
public sealed class WaterfallMark : ChartMark
{
    public override string Name => "waterfall";

    public override IReadOnlyList<string> Channels => ["x", "y"];

    protected override string[] Options => ["total", "start", "up", "down"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedCategories(input, "x");
        NeedNumbers(input, "y");
        string? totalLabel = options.GetValueOrDefault("total") switch
        {
            null or true => "Total",
            false => null,
            string s => s,
            _ => throw new SinewPluginException("total must be true, false or the total bar's label"),
        };
        double start = Number(options, "start", 0, double.MinValue, double.MaxValue);
        var y = input.Column("y");
        var x = new SinewColumn("x", "text");
        var steps = new Output().Add(x).Like("from", y).Like("to", y).Text("kind");
        var links = new Output().Add(x).Like("y", y).Number("dx").Text("group");
        if (input.Has("facet"))
        {
            steps.Like("facet", input.Column("facet"));
            links.Like("facet", input.Column("facet"));
        }

        foreach (var group in input.Groups("facet"))
        {
            object? facet = input.Get(group.Rows[0], "facet");
            object?[] Row(params object?[] cells) => input.Has("facet") ? [.. cells, facet] : cells;
            double running = start;
            string? previous = null;
            int step = 0;
            foreach (int r in group.Rows)
            {
                if (input.Number(r, "y") is not double change)
                {
                    continue;
                }

                string label = Convert.ToString(input.Get(r, "x"), CultureInfo.InvariantCulture) ?? "";
                double next = running + change;
                steps.Row(Row(label, Values.FromDouble(running, y), Values.FromDouble(next, y), change >= 0 ? "up" : "down"));
                if (previous is not null)
                {
                    string g = (step++).ToString(CultureInfo.InvariantCulture);
                    links.Row(Row(previous, Values.FromDouble(running, y), 0.3m, g));
                    links.Row(Row(label, Values.FromDouble(running, y), -0.3m, g));
                }

                previous = label;
                running = next;
            }

            if (totalLabel is not null && previous is not null)
            {
                steps.Row(Row(totalLabel, Values.FromDouble(start, y), Values.FromDouble(running, y), "total"));
                string g = (step++).ToString(CultureInfo.InvariantCulture);
                links.Row(Row(previous, Values.FromDouble(running, y), 0.3m, g));
                links.Row(Row(totalLabel, Values.FromDouble(running, y), -0.3m, g));
            }
        }

        // first every step, unseen, so the categories keep their order: the steps as they come, then the total
        var table = steps.Table();
        var layers = new List<MarkLayer>
        {
            new("rect", table, new Dictionary<string, string> { ["x"] = "x", ["y"] = "from", ["y2"] = "to" },
                new Dictionary<string, object?> { ["width"] = 0.6m, ["opacity"] = 0m }),
        };
        foreach (var (kind, fallback) in new[] { ("up", "green"), ("down", "red"), ("total", "blue") })
        {
            var rows = table.Rows.Where(r => (string?)r[3] == kind).ToList();
            if (rows.Count == 0)
            {
                continue;
            }

            string color = kind == "total" ? fallback : options.GetValueOrDefault(kind) as string ?? fallback;
            layers.Add(new MarkLayer("rect", new SinewTable(table.Columns, rows),
                new Dictionary<string, string> { ["x"] = "x", ["y"] = "from", ["y2"] = "to" },
                new Dictionary<string, object?> { ["color"] = color, ["width"] = 0.6m, ["opacity"] = 1m }));
        }

        if (links.Count > 0)
        {
            layers.Add(new MarkLayer("line", links.Table(), new Dictionary<string, string> { ["x"] = "x", ["y"] = "y", ["dx"] = "dx", ["group"] = "group" },
                new Dictionary<string, object?> { ["color"] = "gray" }));
        }

        return layers;
    }
}

/// <summary><c>charts.lollipop()</c>: a stem from zero to each value with a dot at its end.</summary>
public sealed class LollipopMark : ChartMark
{
    public override string Name => "lollipop";

    public override IReadOnlyList<string> Channels => ["x", "y", "color?"];

    protected override string[] Options => [];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        // stems go along whichever axis holds the numbers
        bool horizontal = input.IsNumeric("x") && !input.IsNumeric("y");
        string category = horizontal ? "y" : "x";
        string value = horizontal ? "x" : "y";
        NeedNumbers(input, value);
        var valueColumn = input.Column(value);
        var stems = Keep(new Output().Like(category, input.Column(category)).Like(value, valueColumn).Text("group"), input);
        var dots = Keep(new Output().Like(category, input.Column(category)).Like(value, valueColumn), input);
        for (int r = 0; r < input.Count; r++)
        {
            var keys = input.Keys(r);
            string g = r.ToString(CultureInfo.InvariantCulture);
            stems.Row(With(input, keys, input.Get(r, category), Values.FromDouble(0, valueColumn), g));
            stems.Row(With(input, keys, input.Get(r, category), input.Get(r, value), g));
            dots.Row(With(input, keys, input.Get(r, category), input.Get(r, value)));
        }

        return
        [
            Layer("line", stems, input, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group" }),
            Layer("points", dots, input, new() { ["x"] = "x", ["y"] = "y" }),
        ];
    }
}

/// <summary><c>charts.dumbbell(x:, x2:, y:)</c>: two values per category joined by a line, such as before and after.</summary>
public sealed class DumbbellMark : ChartMark
{
    public override string Name => "dumbbell";

    public override IReadOnlyList<string> Channels => ["x", "x2", "y"];

    protected override string[] Options => ["from", "to"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "x", "x2");
        NeedCategories(input, "y");
        string from = options.GetValueOrDefault("from") as string ?? "gray";
        string to = options.GetValueOrDefault("to") as string ?? "blue";
        var x = input.Column("x");
        var y = input.Column("y");
        var bars = new Output().Like("x", x).Like("y", y).Text("group");
        var starts = new Output().Like("x", x).Like("y", y);
        var ends = new Output().Like("x", x).Like("y", y);
        foreach (var output in new[] { bars, starts, ends })
        {
            if (input.Has("facet"))
            {
                output.Like("facet", input.Column("facet"));
            }
        }

        for (int r = 0; r < input.Count; r++)
        {
            object?[] Row(params object?[] cells) => input.Has("facet") ? [.. cells, input.Get(r, "facet")] : cells;
            string g = r.ToString(CultureInfo.InvariantCulture);
            bars.Row(Row(input.Get(r, "x"), input.Get(r, "y"), g));
            bars.Row(Row(input.Get(r, "x2"), input.Get(r, "y"), g));
            starts.Row(Row(input.Get(r, "x"), input.Get(r, "y")));
            ends.Row(Row(input.Get(r, "x2"), input.Get(r, "y")));
        }

        var encodings = new Dictionary<string, string> { ["x"] = "x", ["y"] = "y" };
        return
        [
            new MarkLayer("line", bars.Table(), new Dictionary<string, string> { ["x"] = "x", ["y"] = "y", ["group"] = "group" }, new Dictionary<string, object?> { ["color"] = "gray" }),
            new MarkLayer("points", starts.Table(), encodings, new Dictionary<string, object?> { ["color"] = from }),
            new MarkLayer("points", ends.Table(), encodings, new Dictionary<string, object?> { ["color"] = to }),
        ];
    }
}
