using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Charts;

/// <summary>What the panel marks share: they draw on a plain 0 to 1 panel, without axes, one layout per facet.</summary>
public abstract class PanelMark : ChartMark
{
    /// <summary>A rectangle on the panel, from (X, Y) to (X2, Y2), y going up.</summary>
    protected readonly record struct Box(double X, double Y, double X2, double Y2)
    {
        public double Width => X2 - X;

        public double Height => Y2 - Y;

        public Box Inset(double dx, double dy) => Width > 2 * dx && Height > 2 * dy ? new(X + dx, Y + dy, X2 - dx, Y2 - dy) : this;
    }

    /// <summary>The input's rows by facet, so each small multiple gets a layout of its own.</summary>
    protected static List<(object? Facet, List<int> Rows)> Facets(Input input)
        => [.. input.Groups("facet").Select(g => (input.Get(g.Rows[0], "facet"), g.Rows))];

    /// <summary>An output with a facet column when the input has one.</summary>
    protected static Output Faceted(Output output, Input input)
    {
        if (input.Has("facet"))
        {
            output.Like("facet", input.Column("facet"));
        }

        return output;
    }

    /// <summary>A row ending with the facet when the input has one.</summary>
    protected static object?[] Row(Input input, object? facet, params object?[] cells) => input.Has("facet") ? [.. cells, facet] : cells;

    protected static MarkLayer PanelLayer(string mark, Output data, Dictionary<string, string> encodings, Dictionary<string, object?>? constants = null, bool square = false)
        => new(mark, data.Table(), encodings, constants, Panel: true) { Square = square };

    protected static string Text(object? value) => value switch
    {
        null => "",
        string s => s,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    protected static decimal D(double value) => (decimal)Math.Round(value, 6);

    /// <summary>Lays values out as rectangles in a box, each about square (the squarified treemap), biggest first.</summary>
    protected static List<(int Index, Box Box)> Squarify(IReadOnlyList<double> values, Box box, double aspect)
    {
        var placed = new List<(int, Box)>();
        var items = values.Select((v, i) => (Index: i, Value: Math.Max(0, v))).Where(t => t.Value > 0).OrderByDescending(t => t.Value).ToList();
        double total = items.Sum(t => t.Value);
        if (total <= 0)
        {
            return placed;
        }

        // work in a space where the panel's width is stretched by its aspect, so tiles look square once drawn
        double x = box.X * aspect, y = box.Y, w = box.Width * aspect, h = box.Height;
        double scale = w * h / total;
        var row = new List<(int Index, double Area)>();

        double Worst(List<(int Index, double Area)> r, double side)
        {
            double sum = r.Sum(t => t.Area), max = r.Max(t => t.Area), min = r.Min(t => t.Area);
            return Math.Max(side * side * max / (sum * sum), sum * sum / (side * side * min));
        }

        void Lay()
        {
            double sum = row.Sum(t => t.Area);
            if (w >= h)
            {
                double width = sum / h, top = y;
                foreach (var (index, area) in row)
                {
                    double height = area / width;
                    placed.Add((index, new Box(x / aspect, top, (x + width) / aspect, top + height)));
                    top += height;
                }

                x += width;
                w -= width;
            }
            else
            {
                double height = sum / w, left = x;
                foreach (var (index, area) in row)
                {
                    double width = area / height;
                    placed.Add((index, new Box(left / aspect, y, (left + width) / aspect, y + height)));
                    left += width;
                }

                y += height;
                h -= height;
            }

            row.Clear();
        }

        foreach (var (index, value) in items)
        {
            var item = (index, value * scale);
            double side = Math.Min(w, h);
            if (row.Count == 0 || Worst([.. row, item], side) <= Worst(row, side))
            {
                row.Add(item);
            }
            else
            {
                Lay();
                row.Add(item);
            }
        }

        if (row.Count > 0)
        {
            Lay();
        }

        return placed;
    }

    /// <summary>The points of a ring segment around the panel's centre, from one angle to another (in turns, clockwise from the top).</summary>
    protected static IEnumerable<(double X, double Y)> Segment(double inner, double outer, double from, double to)
    {
        int steps = Math.Max(2, (int)Math.Ceiling((to - from) * 96));
        for (int i = 0; i <= steps; i++)
        {
            yield return Polar(outer, from + ((to - from) * i / steps));
        }

        for (int i = steps; i >= 0; i--)
        {
            yield return Polar(inner, from + ((to - from) * i / steps));
        }
    }

    protected static (double X, double Y) Polar(double radius, double turns)
    {
        double angle = turns * 2 * Math.PI;
        return (0.5 + (radius * Math.Sin(angle)), 0.5 + (radius * Math.Cos(angle)));
    }
}

/// <summary>
/// <c>charts.treemap()</c>: nested rectangles sized by a number, as <c>chart(t, label: product, size: sales, color: region)</c>.
/// With a colour, the colours are the outer level and the labels sit inside them.
/// </summary>
public sealed class TreemapMark : PanelMark
{
    public override string Name => "treemap";

    public override IReadOnlyList<string> Channels => ["label", "size", "color?"];

    protected override string[] Options => ["aspect", "gap"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "size");
        double aspect = Number(options, "aspect", 1.6, 0.2, 5);
        double gap = Number(options, "gap", 0.004, 0, 0.05);
        var tiles = Keep(new Output().Number("x").Number("y").Number("x2").Number("y2").Text("label").Like("size", input.Column("size")), input);
        foreach (var (facet, rows) in Facets(input))
        {
            var parents = input.Has("color")
                ? rows.GroupBy(r => Values.Key(input.Get(r, "color"))).Select(g => g.ToList()).ToList()
                : [rows];
            var parentBoxes = Squarify([.. parents.Select(p => p.Sum(r => input.Number(r, "size") ?? 0))], new Box(0, 0, 1, 1), aspect);
            foreach (var (p, parentBox) in parentBoxes)
            {
                var children = parents[p];
                var inner = parents.Count > 1 ? parentBox.Inset(gap * 2 / aspect, gap * 2) : parentBox;
                foreach (var (c, box) in Squarify([.. children.Select(r => input.Number(r, "size") ?? 0)], inner, aspect))
                {
                    int r = children[c];
                    var b = box.Inset(gap / aspect, gap);
                    tiles.Row(With(input, input.Keys(r), D(b.X), D(b.Y), D(b.X2), D(b.Y2), Text(input.Get(r, "label")), input.Get(r, "size")));
                }
            }
        }

        return [Layer("rect", tiles, input, new() { ["x"] = "x", ["y"] = "y", ["x2"] = "x2", ["y2"] = "y2", ["label"] = "label" }) with { Panel = true }];
    }
}

/// <summary>
/// <c>charts.sunburst()</c>: rings of slices sized by a number. With a colour, the colours are the inner ring and the
/// labels the outer one; without, one ring of labels, like a donut.
/// </summary>
public sealed class SunburstMark : PanelMark
{
    public override string Name => "sunburst";

    public override IReadOnlyList<string> Channels => ["label", "size", "color?"];

    protected override string[] Options => ["hole"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "size");
        double hole = Number(options, "hole", 0.25, 0, 0.9);
        const double Outer = 0.48;
        bool rings = input.Has("color");
        double r0 = Outer * hole, r1 = rings ? r0 + ((Outer - r0) * 0.45) : Outer;
        var slices = Keep(new Output().Number("x").Number("y").Text("group").Number("opacity"), input);
        var labels = Faceted(new Output().Number("x").Number("y").Text("label"), input);
        int id = 0;
        foreach (var (facet, rows) in Facets(input))
        {
            var parents = rings
                ? rows.GroupBy(r => Values.Key(input.Get(r, "color"))).Select(g => g.ToList()).ToList()
                : [rows];
            double total = rows.Sum(r => Math.Max(0, input.Number(r, "size") ?? 0));
            if (total <= 0)
            {
                continue;
            }

            double angle = 0;
            foreach (var parent in parents)
            {
                double parentShare = parent.Sum(r => Math.Max(0, input.Number(r, "size") ?? 0)) / total;
                if (rings)
                {
                    string g = (id++).ToString(CultureInfo.InvariantCulture);
                    foreach (var (x, y) in Segment(r0, r1, angle, angle + parentShare))
                    {
                        slices.Row(With(input, input.Keys(parent[0]), D(x), D(y), g, 0.9m));
                    }

                    Label(labels, input, facet, Text(input.Get(parent[0], "color")), (r0 + r1) / 2, angle, parentShare);
                }

                double inner = rings ? r1 + 0.005 : r0;
                foreach (int r in parent)
                {
                    double share = Math.Max(0, input.Number(r, "size") ?? 0) / total;
                    if (share <= 0)
                    {
                        continue;
                    }

                    string g = (id++).ToString(CultureInfo.InvariantCulture);
                    foreach (var (x, y) in Segment(inner, Outer, angle, angle + share))
                    {
                        slices.Row(With(input, input.Keys(r), D(x), D(y), g, rings ? 0.6m : 0.85m));
                    }

                    Label(labels, input, facet, Text(input.Get(r, "label")), (inner + Outer) / 2, angle, share);
                    angle += share;
                }
            }
        }

        var layers = new List<MarkLayer> { Layer("shape", slices, input, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group", ["opacity"] = "opacity" }) with { Panel = true, Square = true } };
        if (labels.Count > 0)
        {
            layers.Add(PanelLayer("text", labels, new() { ["x"] = "x", ["y"] = "y", ["label"] = "label" }, square: true));
        }

        return layers;
    }

    private static void Label(Output labels, Input input, object? facet, string text, double radius, double from, double share)
    {
        if (share < 0.04 || text.Length == 0)
        {
            return;
        }

        var (x, y) = Polar(radius, from + (share / 2));
        labels.Row(Row(input, facet, D(x), D(y - 0.02), text));
    }
}

/// <summary><c>charts.sankey()</c>: flows from sources to targets, as bands as wide as the amount, as <c>chart(t, source: from_team, target: to_team, size: people)</c>.</summary>
public sealed class SankeyMark : PanelMark
{
    public override string Name => "sankey";

    public override IReadOnlyList<string> Channels => ["source", "target", "size"];

    protected override string[] Options => ["gap", "node"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "size");
        double gap = Number(options, "gap", 0.04, 0, 0.3);
        double nodeWidth = Number(options, "node", 0.02, 0.002, 0.2);
        var flows = Faceted(new Output().Number("x").Number("y").Text("group").Text("from"), input);
        var nodes = Faceted(new Output().Number("x").Number("y").Number("x2").Number("y2").Text("node"), input);
        var labels = Faceted(new Output().Number("x").Number("y").Text("label"), input);
        int id = 0;
        foreach (var (facet, rows) in Facets(input))
        {
            var links = rows
                .Select(r => (From: Text(input.Get(r, "source")), To: Text(input.Get(r, "target")), Size: input.Number(r, "size") ?? 0))
                .Where(l => l.Size > 0 && l.From.Length > 0 && l.To.Length > 0 && l.From != l.To)
                .ToList();
            if (links.Count == 0)
            {
                continue;
            }

            var names = links.SelectMany(l => new[] { l.From, l.To }).Distinct().ToList();

            // each node's column: the longest path to it from a node nothing flows into
            var depth = names.ToDictionary(n => n, _ => 0);
            for (int pass = 0; pass < names.Count; pass++)
            {
                bool changed = false;
                foreach (var l in links)
                {
                    if (depth[l.To] < depth[l.From] + 1 && depth[l.From] + 1 < names.Count)
                    {
                        depth[l.To] = depth[l.From] + 1;
                        changed = true;
                    }
                }

                if (!changed)
                {
                    break;
                }
            }

            int columns = depth.Values.Max() + 1;
            var size = names.ToDictionary(n => n, n => Math.Max(links.Where(l => l.From == n).Sum(l => l.Size), links.Where(l => l.To == n).Sum(l => l.Size)));
            var byColumn = names.GroupBy(n => depth[n]).ToDictionary(g => g.Key, g => g.ToList());
            double scale = byColumn.Values.Min(c => (1 - (gap * (c.Count - 1))) / c.Sum(n => size[n]));
            var top = new Dictionary<string, double>();
            var left = new Dictionary<string, double>();
            foreach (var (column, members) in byColumn)
            {
                double used = members.Sum(n => size[n] * scale) + (gap * (members.Count - 1));
                double y = 1 - ((1 - used) / 2);
                double x = columns == 1 ? 0.5 - (nodeWidth / 2) : column * (1 - nodeWidth) / (columns - 1);
                foreach (string n in members)
                {
                    top[n] = y;
                    left[n] = x;
                    nodes.Row(Row(input, facet, D(x), D(y - (size[n] * scale)), D(x + nodeWidth), D(y), n));
                    bool last = column == columns - 1 && columns > 1;
                    labels.Row(Row(input, facet, D(last ? x - 0.05 : x + nodeWidth + 0.05), D(y - (size[n] * scale / 2) - 0.02), n));
                    y -= (size[n] * scale) + gap;
                }
            }

            // flows leave each node top first, in the order of their targets, and arrive in the order of their sources
            var outAt = new Dictionary<string, double>(top);
            var inAt = new Dictionary<string, double>(top);
            foreach (var l in links.OrderBy(l => left[l.From]).ThenByDescending(l => top[l.From]).ThenByDescending(l => top[l.To]))
            {
                double band = l.Size * scale;
                double x0 = left[l.From] + nodeWidth, x1 = left[l.To];
                double s1 = outAt[l.From], s0 = s1 - band;
                double t1 = inAt[l.To], t0 = t1 - band;
                outAt[l.From] = s0;
                inAt[l.To] = t0;
                string g = (id++).ToString(CultureInfo.InvariantCulture);
                const int Steps = 24;
                for (int i = 0; i <= Steps; i++)
                {
                    double t = (double)i / Steps, ease = t * t * (3 - (2 * t));
                    flows.Row(Row(input, facet, D(x0 + ((x1 - x0) * t)), D(s1 + ((t1 - s1) * ease)), g, l.From));
                }

                for (int i = Steps; i >= 0; i--)
                {
                    double t = (double)i / Steps, ease = t * t * (3 - (2 * t));
                    flows.Row(Row(input, facet, D(x0 + ((x1 - x0) * t)), D(s0 + ((t0 - s0) * ease)), g, l.From));
                }
            }
        }

        return
        [
            PanelLayer("shape", flows, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group", ["color"] = "from" }, new() { ["opacity"] = 0.45m }),
            PanelLayer("rect", nodes, new() { ["x"] = "x", ["y"] = "y", ["x2"] = "x2", ["y2"] = "y2" }, new() { ["color"] = "gray", ["opacity"] = 1m }),
            PanelLayer("text", labels, new() { ["x"] = "x", ["y"] = "y", ["label"] = "label" }),
        ];
    }
}

/// <summary><c>charts.funnel()</c>: stages as centred bars that narrow with their number, each with its share of the first.</summary>
public sealed class FunnelMark : PanelMark
{
    public override string Name => "funnel";

    public override IReadOnlyList<string> Channels => ["x", "y"];

    protected override string[] Options => ["percent"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedCategories(input, "x");
        NeedNumbers(input, "y");
        bool percent = Flag(options, "percent", true);
        var bars = Faceted(new Output().Number("x").Number("y").Number("x2").Number("y2").Text("stage"), input);
        var necks = Faceted(new Output().Number("x").Number("y").Text("group"), input);
        var labels = Faceted(new Output().Number("x").Number("y").Text("label"), input);
        int id = 0;
        foreach (var (facet, rows) in Facets(input))
        {
            var stages = rows.Where(r => input.Number(r, "y") is not null).ToList();
            if (stages.Count == 0)
            {
                continue;
            }

            double max = stages.Max(r => input.Number(r, "y")!.Value);
            double first = input.Number(stages[0], "y")!.Value;
            double step = 1.0 / stages.Count, height = step * 0.7;
            const double Centre = 0.64, Half = 0.34;
            for (int i = 0; i < stages.Count; i++)
            {
                double value = input.Number(stages[i], "y")!.Value;
                double half = max > 0 ? Math.Max(0.005, value / max * Half) : 0.005;
                double top = 1 - (i * step), bottom = top - height;
                string stage = Text(input.Get(stages[i], "x"));
                bars.Row(Row(input, facet, D(Centre - half), D(bottom), D(Centre + half), D(top), stage));
                string amount = Text(input.Get(stages[i], "y"));
                string share = percent && first > 0 && i > 0 ? $" ({(value / first * 100).ToString("0.#", CultureInfo.InvariantCulture)}%)" : "";
                labels.Row(Row(input, facet, 0.14m, D(bottom + (height / 2) - 0.015), $"{stage}: {amount}{share}"));
                if (i + 1 < stages.Count)
                {
                    double next = input.Number(stages[i + 1], "y")!.Value;
                    double nextHalf = max > 0 ? Math.Max(0.005, next / max * Half) : 0.005;
                    double nextTop = 1 - ((i + 1) * step);
                    string g = (id++).ToString(CultureInfo.InvariantCulture);
                    necks.Row(Row(input, facet, D(Centre - half), D(bottom), g));
                    necks.Row(Row(input, facet, D(Centre + half), D(bottom), g));
                    necks.Row(Row(input, facet, D(Centre + nextHalf), D(nextTop), g));
                    necks.Row(Row(input, facet, D(Centre - nextHalf), D(nextTop), g));
                }
            }
        }

        var layers = new List<MarkLayer>();
        if (necks.Count > 0)
        {
            layers.Add(PanelLayer("shape", necks, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group" }, new() { ["opacity"] = 0.2m }));
        }

        layers.Add(PanelLayer("rect", bars, new() { ["x"] = "x", ["y"] = "y", ["x2"] = "x2", ["y2"] = "y2" }, new() { ["opacity"] = 0.85m }));
        layers.Add(PanelLayer("text", labels, new() { ["x"] = "x", ["y"] = "y", ["label"] = "label" }));
        return layers;
    }
}

/// <summary><c>charts.radar()</c>: one spoke per category, values as distance from the centre, one outline per colour.</summary>
public sealed class RadarMark : PanelMark
{
    public override string Name => "radar";

    public override IReadOnlyList<string> Channels => ["x", "y", "color?"];

    protected override string[] Options => ["max", "rings", "fill"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedCategories(input, "x");
        NeedNumbers(input, "y");
        int ringCount = (int)Number(options, "rings", 4, 0, 10);
        bool fill = Flag(options, "fill", true);
        const double Radius = 0.4;
        var grid = Faceted(new Output().Number("x").Number("y").Text("group"), input);
        var labels = Faceted(new Output().Number("x").Number("y").Text("label"), input);
        var areas = Keep(new Output().Number("x").Number("y").Text("group"), input);
        var outlines = Keep(new Output().Number("x").Number("y").Text("group"), input);
        var dots = Keep(new Output().Number("x").Number("y").Like("value", input.Column("y")).Text("axis"), input);
        int id = 0;
        foreach (var (facet, rows) in Facets(input))
        {
            var spokes = rows.Select(r => Text(input.Get(r, "x"))).Distinct().ToList();
            if (spokes.Count < 3)
            {
                throw new SinewPluginException($"radar() needs at least three categories on x, not {spokes.Count}");
            }

            double max = Number(options, "max", 0, 0, double.MaxValue) is > 0 and var m ? m : rows.Max(r => input.Number(r, "y") ?? 0);
            max = max <= 0 ? 1 : max;
            double Turn(int i) => (double)i / spokes.Count;

            for (int ring = 1; ring <= ringCount; ring++)
            {
                double radius = Radius * ring / ringCount;
                for (int i = 0; i < spokes.Count; i++)
                {
                    string g = (id++).ToString(CultureInfo.InvariantCulture);
                    var (x0, y0) = Polar(radius, Turn(i));
                    var (x1, y1) = Polar(radius, Turn(i + 1));
                    grid.Row(Row(input, facet, D(x0), D(y0), g));
                    grid.Row(Row(input, facet, D(x1), D(y1), g));
                }
            }

            for (int i = 0; i < spokes.Count; i++)
            {
                string g = (id++).ToString(CultureInfo.InvariantCulture);
                var (x, y) = Polar(Radius, Turn(i));
                grid.Row(Row(input, facet, 0.5m, 0.5m, g));
                grid.Row(Row(input, facet, D(x), D(y), g));
                var (lx, ly) = Polar(Radius + 0.06, Turn(i));
                labels.Row(Row(input, facet, D(lx), D(ly - 0.015), spokes[i]));
            }

            foreach (var series in input.Groups("facet", "color").Where(g => Equals(Values.Key(input.Get(g.Rows[0], "facet")), Values.Key(facet))))
            {
                var keys = input.Keys(series.Rows[0]);
                var points = new List<(double X, double Y)>();
                for (int i = 0; i < spokes.Count; i++)
                {
                    int? row = series.Rows.Cast<int?>().FirstOrDefault(r => Text(input.Get(r!.Value, "x")) == spokes[i]);
                    double value = row is int r ? input.Number(r, "y") ?? 0 : 0;
                    var point = Polar(Radius * Math.Clamp(value / max, 0, 1.1), Turn(i));
                    points.Add(point);
                    if (row is int rr)
                    {
                        dots.Row(With(input, keys, D(point.X), D(point.Y), input.Get(rr, "y"), spokes[i]));
                    }
                }

                string area = (id++).ToString(CultureInfo.InvariantCulture);
                foreach (var (x, y) in points)
                {
                    areas.Row(With(input, keys, D(x), D(y), area));
                }

                for (int i = 0; i < points.Count; i++)
                {
                    string g = (id++).ToString(CultureInfo.InvariantCulture);
                    outlines.Row(With(input, keys, D(points[i].X), D(points[i].Y), g));
                    outlines.Row(With(input, keys, D(points[(i + 1) % points.Count].X), D(points[(i + 1) % points.Count].Y), g));
                }
            }
        }

        var layers = new List<MarkLayer>
        {
            PanelLayer("line", grid, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group" }, new() { ["color"] = "#cccccc" }, square: true),
            PanelLayer("text", labels, new() { ["x"] = "x", ["y"] = "y", ["label"] = "label" }, square: true),
        };
        if (fill)
        {
            layers.Add(Layer("shape", areas, input, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group" }, new() { ["opacity"] = 0.25m }) with { Panel = true, Square = true });
        }

        layers.Add(Layer("line", outlines, input, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group" }) with { Panel = true, Square = true });
        layers.Add(Layer("points", dots, input, new() { ["x"] = "x", ["y"] = "y" }) with { Panel = true, Square = true });
        return layers;
    }
}
