using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Charts;

/// <summary>
/// <c>charts.bullet()</c>: a value as a thin bar over shaded ranges, with a tick at its target, one row per category:
/// <c>chart(t, x: actual, y: metric, target: goal) + charts.bullet(ranges: [50, 75, 100])</c>.
/// </summary>
public sealed class BulletMark : ChartMark
{
    public override string Name => "bullet";

    public override IReadOnlyList<string> Channels => ["x", "y", "target?"];

    protected override string[] Options => ["ranges", "color"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "x");
        NeedCategories(input, "y");
        if (input.Has("target"))
        {
            NeedNumbers(input, "target");
        }

        var x = input.Column("x");
        var y = input.Column("y");
        // without ranges, each row gets its own: 60%, 85% and 110% of its value or target, whichever is bigger
        double[]? ranges = options.GetValueOrDefault("ranges") switch
        {
            null => null,
            IEnumerable<object?> list when list.Select(Values.ToDouble).ToList() is var numbers && numbers.All(n => n is not null) && numbers.Count > 0
                => [.. numbers.Select(n => n!.Value).Order()],
            _ => throw new SinewPluginException("ranges must be a list of numbers, such as [50, 75, 100]"),
        };
        string color = options.GetValueOrDefault("color") as string ?? "blue";

        var layers = new List<MarkLayer>();
        double[] shades = [0.35, 0.22, 0.12, 0.08, 0.05];
        double[] RangesOf(int r)
        {
            if (ranges is not null)
            {
                return ranges;
            }

            double top = Math.Max(input.Number(r, "x") ?? 0, input.Number(r, "target") ?? 0);
            return [top * 0.6, top * 0.85, top * 1.1];
        }

        int count = ranges?.Length ?? 3;
        for (int i = count - 1; i >= 0; i--)
        {
            var band = Keep(new Output().Like("x", x).Like("x2", x).Like("y", y), input);
            for (int r = 0; r < input.Count; r++)
            {
                band.Row(With(input, input.Keys(r), Values.FromDouble(0, x), Values.FromDouble(RangesOf(r)[i], x), input.Get(r, "y")));
            }

            layers.Add(new MarkLayer("rect", band.Table(), new Dictionary<string, string> { ["x"] = "x", ["x2"] = "x2", ["y"] = "y" },
                new Dictionary<string, object?> { ["color"] = "gray", ["height"] = 0.7m, ["opacity"] = (decimal)shades[Math.Min(i, shades.Length - 1)] }));
        }

        var bars = Keep(new Output().Like("x", x).Like("x2", x).Like("y", y), input);
        var targets = Keep(new Output().Like("x", x).Like("x2", x).Like("y", y), input);
        for (int r = 0; r < input.Count; r++)
        {
            var keys = input.Keys(r);
            bars.Row(With(input, keys, Values.FromDouble(0, x), input.Get(r, "x"), input.Get(r, "y")));
            if (input.Get(r, "target") is { } target)
            {
                targets.Row(With(input, keys, target, target, input.Get(r, "y")));
            }
        }

        var encodings = new Dictionary<string, string> { ["x"] = "x", ["x2"] = "x2", ["y"] = "y" };
        layers.Add(new MarkLayer("rect", bars.Table(), encodings, new Dictionary<string, object?> { ["color"] = color, ["height"] = 0.28m, ["opacity"] = 1m }));
        if (targets.Count > 0)
        {
            layers.Add(new MarkLayer("rect", targets.Table(), encodings, new Dictionary<string, object?> { ["color"] = "#222222", ["height"] = 0.55m, ["opacity"] = 1m }));
        }

        return layers;
    }
}

/// <summary><c>charts.gantt()</c>: tasks as bars from their start to their end, as <c>chart(t, x: start, x2: finish, y: task)</c>.</summary>
public sealed class GanttMark : ChartMark
{
    public override string Name => "gantt";

    public override IReadOnlyList<string> Channels => ["x", "x2", "y", "color?"];

    protected override string[] Options => ["height"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        NeedNumbers(input, "x", "x2");
        NeedCategories(input, "y");
        double height = Number(options, "height", 0.6, 0.05, 1);
        var tasks = Keep(new Output().Like("x", input.Column("x")).Like("x2", input.Column("x2")).Like("y", input.Column("y")), input);
        for (int r = 0; r < input.Count; r++)
        {
            if (input.Get(r, "x") is { } start && input.Get(r, "x2") is { } end)
            {
                tasks.Row(With(input, input.Keys(r), start, end, input.Get(r, "y")));
            }
        }

        return [Layer("rect", tasks, input, new() { ["x"] = "x", ["x2"] = "x2", ["y"] = "y" }, new() { ["height"] = (decimal)height, ["opacity"] = 0.9m })];
    }
}

/// <summary>
/// <c>charts.calendar()</c>: one square per day, in weeks across and weekdays down, shaded by a number:
/// <c>chart(t, x: day, color: sales) + charts.calendar()</c>.
/// </summary>
public sealed class CalendarMark : ChartMark
{
    public override string Name => "calendar";

    public override IReadOnlyList<string> Channels => ["x", "color"];

    protected override string[] Options => ["start"];

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        if (input.Column("x")?.Type is not ("date" or "datetime"))
        {
            throw new SinewPluginException($"x must be a date column, not {input.Column("x")?.Type ?? "missing"}");
        }

        NeedNumbers(input, "color");
        var first = Choice(options, "start", "monday", "monday", "sunday") == "monday" ? DayOfWeek.Monday : DayOfWeek.Sunday;
        var days = new List<(DateOnly Day, int Row)>();
        for (int r = 0; r < input.Count; r++)
        {
            DateOnly? day = input.Get(r, "x") switch
            {
                DateOnly d => d,
                DateTime dt => DateOnly.FromDateTime(dt),
                _ => null,
            };
            if (day is DateOnly found)
            {
                days.Add((found, r));
            }
        }

        if (days.Count == 0)
        {
            throw new SinewPluginException("calendar() needs at least one date");
        }

        DateOnly WeekOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek - (int)first) + 7) % 7);
        var from = WeekOf(days.Min(d => d.Day));
        var to = WeekOf(days.Max(d => d.Day));
        bool years = from.Year != to.Year;
        string Week(DateOnly week) => week.ToString(years ? "d MMM yyyy" : "d MMM", CultureInfo.InvariantCulture);
        string Weekday(DateOnly d) => d.ToString("ddd", CultureInfo.InvariantCulture);

        // first every week and weekday, unseen, so both axes keep calendar order
        var grid = new Output().Text("week").Text("weekday");
        if (input.Has("facet"))
        {
            grid.Like("facet", input.Column("facet"));
        }

        foreach (var facet in input.Has("facet") ? input.Groups("facet").Select(g => input.Get(g.Rows[0], "facet")).ToList() : [null])
        {
            for (int i = 0; i < 7; i++)
            {
                var day = from.AddDays(i);
                for (var week = from; week <= to; week = week.AddDays(7))
                {
                    object?[] cells = [Week(week), Weekday(day)];
                    grid.Row(input.Has("facet") ? [.. cells, facet] : cells);
                }
            }
        }

        var cellsOut = new Output().Text("week").Text("weekday").Like("value", input.Column("color")).Like("day", input.Column("x"));
        if (input.Has("facet"))
        {
            cellsOut.Like("facet", input.Column("facet"));
        }

        foreach (var (day, r) in days)
        {
            object?[] cells = [Week(WeekOf(day)), Weekday(day), input.Get(r, "color"), input.Get(r, "x")];
            cellsOut.Row(input.Has("facet") ? [.. cells, input.Get(r, "facet")] : cells);
        }

        var encodings = new Dictionary<string, string> { ["x"] = "week", ["y"] = "weekday" };
        return
        [
            new MarkLayer("rect", grid.Table(), encodings, new Dictionary<string, object?> { ["width"] = 0.9m, ["height"] = 0.9m, ["opacity"] = 0m }),
            new MarkLayer("rect", cellsOut.Table(), new Dictionary<string, string>(encodings) { ["color"] = "value" },
                new Dictionary<string, object?> { ["width"] = 0.9m, ["height"] = 0.9m, ["opacity"] = 1m }),
        ];
    }
}
