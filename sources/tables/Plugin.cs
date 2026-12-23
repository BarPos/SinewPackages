using BarPos.Sinew.Sdk;

namespace SinewPlugins.Tables;

/// <summary>
/// Publication-ready tables, and the data operations that Sinew has no verb for. Every styling function takes a table or a styled table first, so they chain with |:
/// <c>monthly | tables.styled(title: "Revenue") | tables.format("total", "currency")</c>. Columns are named
/// as text, such as <c>"total"</c>, or as a list of texts.
/// </summary>
public sealed class Plugin : ISinewPlugin
{
    public static readonly string[] Ramps = ["blue", "green", "red", "orange", "purple", "gray", "diverging"];

    public static readonly string[] Aggregates = ["sum", "mean", "median", "min", "max", "count"];

    public static readonly string[] NumberStyles = ["number", "plain", "currency", "percent", "compact", "scientific", "date"];

    public string Name => "tables";

    public void Register(IPluginRegistry registry)
    {
        void Add(string name, string[] parameters, Action<Styled, IReadOnlyList<object?>> change)
            => registry.AddFunction(new PluginFunction(name, ["table", .. parameters], args =>
            {
                var styled = Styled.From(args[0], name);
                change(styled, args);
                return styled.ToObject();
            }));

        Add("styled", ["title?", "subtitle?"], (s, a) =>
        {
            s.Title = OptionalText(a, 1, "styled", "title") ?? s.Title;
            s.Subtitle = OptionalText(a, 2, "styled", "subtitle") ?? s.Subtitle;
        });
        Add("footnote", ["text", "column?"], (s, a) =>
            s.Notes.Add((Text(a, 1, "footnote", "text"), OptionalText(a, 2, "footnote", "column") is { } column ? s.Column(column, "footnote") : null)));
        Add("source", ["text"], (s, a) => s.Source = Text(a, 1, "source", "text"));
        Add("label", ["column", "text"], (s, a) => s.Labels[s.Column(Text(a, 1, "label", "column"), "label")] = Text(a, 2, "label", "text"));
        Add("spanner", ["text", "columns"], (s, a) =>
        {
            var columns = Columns(s, a, 2, "spanner");
            var indexes = columns.Select(c => s.IndexOf(c)).Order().ToList();
            if (indexes[^1] - indexes[0] + 1 != indexes.Count)
            {
                throw new SinewPluginException("the columns must sit next to each other; move them together first with tables.move");
            }

            s.Spanners.Add((Text(a, 1, "spanner", "text"), columns));
        });
        Add("hide", ["columns"], (s, a) => s.Hidden.UnionWith(Columns(s, a, 1, "hide")));
        Add("move", ["columns", "after?"], (s, a) =>
        {
            var moved = Columns(s, a, 1, "move");
            string? after = OptionalText(a, 2, "move", "after") is { } name ? s.Column(name, "move") : null;
            if (after is not null && moved.Contains(after))
            {
                throw new SinewPluginException("a column cannot be moved after itself");
            }

            var order = (s.Order ?? [.. s.Table.Columns.Select(c => c.Name)]).Where(c => !moved.Contains(c)).ToList();
            order.InsertRange(after is null ? 0 : order.IndexOf(after) + 1, moved);
            s.Order = order;
        });
        Add("format", ["columns", "style", "places?", "pattern?"], (s, a) =>
        {
            string style = Choice(Text(a, 2, "format", "style"), NumberStyles, "format", "style");
            int? places = OptionalWhole(a, 3, "format", "places", 0, 12);
            string? pattern = OptionalText(a, 4, "format", "pattern");
            foreach (string column in Columns(s, a, 1, "format"))
            {
                string type = s.Table.Columns[s.IndexOf(column)].Type;
                bool fits = style == "date" ? type is "date" or "datetime" : type is "number" or "float";
                if (!fits)
                {
                    throw new SinewPluginException($"'{column}' is a {type} column, and \"{style}\" is for {(style == "date" ? "dates" : "numbers")}");
                }

                if (style == "currency" && s.Table.Columns[s.IndexOf(column)].Unit is null)
                {
                    throw new SinewPluginException($"'{column}' has no unit, so it has no currency to show; give the column one, as in read csv … as {{ {column}: zl }}");
                }

                s.Formats[column] = new NumberStyle(style, places, pattern);
            }
        });
        Add("group_rows", ["column", "subtotals?"], (s, a) =>
        {
            s.GroupBy = s.Column(Text(a, 1, "group_rows", "column"), "group_rows");
            s.Subtotals = OptionalText(a, 2, "group_rows", "subtotals") is { } fn ? Choice(fn, Aggregates, "group_rows", "subtotals") : null;
        });
        Add("totals", ["columns?", "function?", "label?"], (s, a) => s.Totals = new TotalsRow(
            a.Count > 1 && a[1] is not null ? Columns(s, a, 1, "totals") : null,
            OptionalText(a, 2, "totals", "function") is { } fn ? Choice(fn, Aggregates, "totals", "function") : "sum",
            OptionalText(a, 3, "totals", "label") ?? "Total"));
        Add("stripe", [], (s, _) => s.Stripe = true);
        Add("color", ["columns", "scale?"], (s, a) =>
        {
            string scale = OptionalText(a, 2, "color", "scale") is { } name ? Choice(name, Ramps, "color", "scale") : "blue";
            foreach (string column in NumberColumns(s, a, 1, "color"))
            {
                s.Scales[column] = scale;
            }
        });
        Add("highlight", ["column", "above?", "below?", "equals?", "background?", "color?", "bold?", "row?"], (s, a) =>
            s.Rules.Add(MakeRule(s, a, "highlight", defaultBackground: Palette.Highlight)));
        Add("bold", ["column", "above?", "below?", "equals?", "row?"], (s, a) =>
        {
            string column = s.Column(Text(a, 1, "bold", "column"), "bold");
            s.Rules.Add(new Rule(column, Arg(a, 2), Arg(a, 3), Arg(a, 4), null, null, true, Flag(a, 5, "bold", "row")));
        });
        Add("bar", ["columns", "color?"], (s, a) =>
        {
            string color = OptionalText(a, 2, "bar", "color") is { } c ? Palette.Parse(c, "bar") : Palette.Bar;
            foreach (string column in NumberColumns(s, a, 1, "bar"))
            {
                s.Bars[column] = color;
            }
        });
        Add("icons", ["columns", "set?", "above?", "below?", "reverse?", "only?"], (s, a) =>
        {
            string set = OptionalText(a, 2, "icons", "set") is { } name ? Choice(name, IconRule.Sets, "icons", "set") : "arrows";
            decimal? above = OptionalNumber(a, 3, "above");
            decimal? below = OptionalNumber(a, 4, "below");
            if (above < below)
            {
                throw new SinewPluginException("above must not be less than below; values between them get the middle icon");
            }

            if (set == "stars" && (above is not null || below is not null || Flag(a, 5, "icons", "reverse")))
            {
                throw new SinewPluginException("\"stars\" shows a rating from 0 to 5, so it takes no above, below or reverse");
            }

            foreach (string column in Columns(s, a, 1, "icons"))
            {
                string type = s.Table.Columns[s.IndexOf(column)].Type;
                if (type is not ("number" or "float") && !(type == "bool" && set != "stars"))
                {
                    throw new SinewPluginException($"'{column}' is a {type} column, and {(set == "stars" ? "stars are for numbers" : "icons are for numbers and true or false")}");
                }

                s.Icons[column] = new IconRule(set, above ?? below, below ?? above, Flag(a, 5, "icons", "reverse"), Flag(a, 6, "icons", "only"));
            }
        });
        Add("spark", ["columns"], (s, a) => s.Sparks.UnionWith(Columns(s, a, 1, "spark")));
        Add("align", ["columns", "side"], (s, a) =>
        {
            string side = Choice(Text(a, 2, "align", "side"), ["left", "right", "center"], "align", "side");
            foreach (string column in Columns(s, a, 1, "align"))
            {
                s.Aligns[column] = side;
            }
        });
        Add("width", ["columns", "characters"], (s, a) =>
        {
            int width = OptionalWhole(a, 2, "width", "characters", 1, 200) ?? throw new SinewPluginException("give the width in characters");
            foreach (string column in Columns(s, a, 1, "width"))
            {
                s.Widths[column] = width;
            }
        });
        Add("wrap", ["columns"], (s, a) => s.Wraps.UnionWith(Columns(s, a, 1, "wrap")));
        Add("paginate", ["rows"], (s, a) => s.PageRows = OptionalWhole(a, 1, "paginate", "rows", 1, 100_000) ?? throw new SinewPluginException("give the number of rows"));

        registry.AddFunction(new PluginFunction("rows", ["table"], args => Styled.From(args[0], "rows").Table));
        registry.AddPresenter(new StyledPresenter());
        RegisterData(registry);
    }

    /// <summary>The functions that shape data. They take a plain table and give a plain table back.</summary>
    private static void RegisterData(IPluginRegistry registry)
    {
        void Add(string name, string[] parameters, Func<Styled, IReadOnlyList<object?>, SinewTable> make)
            => registry.AddFunction(new PluginFunction(name, ["table", .. parameters], args => make(Plain(args.Count > 0 ? args[0] : null), args)));

        Add("rollup", ["by", "sum?", "mean?", "median?", "min?", "max?", "count?", "cube?", "label?"], (s, a) =>
        {
            var by = Columns(s, a, 1, "rollup");
            var asked = new List<(string Function, string Column)>();
            foreach (var (function, index) in new[] { ("sum", 2), ("mean", 3), ("median", 4), ("min", 5), ("max", 6) })
            {
                if (Arg(a, index) is not null)
                {
                    asked.AddRange((function is "min" or "max" ? Columns(s, a, index, "rollup") : NumberColumns(s, a, index, "rollup")).Select(c => (function, c)));
                }
            }

            bool count = Flag(a, 7, "rollup", "count");
            if (asked.Count == 0 && !count)
            {
                throw new SinewPluginException("say what to work out for each group, such as sum: \"total\" or count: true");
            }

            if (by.Count > 8)
            {
                throw new SinewPluginException("by takes at most 8 columns");
            }

            // a column worked out in one way keeps its name; in several, each name says which: total_sum, total_mean
            var measures = asked.Select(m => new Shape.Measure(
                m.Function,
                s.IndexOf(m.Column),
                asked.Count(other => other.Column == m.Column) > 1 ? $"{m.Column}_{m.Function}" : m.Column)).ToList();
            return Shape.Rollup(s.Table, Indexes(s, by), measures, count, Flag(a, 8, "rollup", "cube"), OptionalText(a, 9, "rollup", "label"));
        });
        Add("crosstab", ["rows", "cols", "values?", "function?", "percent?", "margins?"], (s, a) =>
        {
            var rows = Columns(s, a, 1, "crosstab");
            string cols = s.Column(Text(a, 2, "crosstab", "cols"), "crosstab");
            if (rows.Contains(cols))
            {
                throw new SinewPluginException($"'{cols}' is in both rows and cols");
            }

            string? values = OptionalText(a, 3, "crosstab", "values") is { } name ? s.Column(name, "crosstab") : null;
            string? function = OptionalText(a, 4, "crosstab", "function") is { } fn ? Choice(fn, Aggregates, "crosstab", "function") : null;
            string? percent = OptionalText(a, 5, "crosstab", "percent") is { } of ? Choice(of, ["row", "col", "all"], "crosstab", "percent") : null;
            if (values is null && function is not (null or "count"))
            {
                throw new SinewPluginException($"give the column to work out the {function} of, as in values: \"total\"");
            }

            function ??= values is null ? "count" : "sum";
            if (percent is not null && function is not ("sum" or "count"))
            {
                throw new SinewPluginException($"percent works with \"sum\" and \"count\": the {function} of the parts does not add up to the whole");
            }

            if (values is not null && function is "sum" or "mean" or "median")
            {
                NumberColumns(s, a, 3, "crosstab");
            }

            return Shape.Crosstab(s.Table, Indexes(s, rows), s.IndexOf(cols), values is null ? null : s.IndexOf(values), function, percent, Flag(a, 6, "crosstab", "margins"));
        });
        Add("transpose", ["names?", "into?"], (s, a) => s.Table.Columns.Count == 0
            ? s.Table
            : Shape.Transpose(
                s.Table,
                OptionalText(a, 1, "transpose", "names") is { } names ? s.IndexOf(s.Column(names, "transpose")) : 0,
                OptionalText(a, 2, "transpose", "into") ?? "column"));
        Add("split_rows", ["column", "separator?"], (s, a) =>
        {
            string separator = OptionalText(a, 2, "split_rows", "separator") ?? ",";
            return separator.Length == 0
                ? throw new SinewPluginException("separator must not be empty")
                : Shape.SplitRows(s.Table, s.IndexOf(s.Column(Text(a, 1, "split_rows", "column"), "split_rows")), separator);
        });
        Add("fuzzy_join", ["other", "on", "right_on?", "threshold?", "by?", "all?", "left?"], (s, a) =>
        {
            var other = Plain(Arg(a, 1), "the table to join");
            var on = Columns(s, a, 2, "fuzzy_join");
            var rightOn = Columns(other, a, Arg(a, 3) is null ? 2 : 3, "fuzzy_join", "in the other table ");
            if (on.Count != rightOn.Count)
            {
                throw new SinewPluginException("on and right_on must name the same number of columns");
            }

            var by = Arg(a, 5) is null ? [] : Columns(s, a, 5, "fuzzy_join");
            var rightBy = by.Count == 0 ? [] : Columns(other, a, 5, "fuzzy_join", "in the other table ");
            return Matching.FuzzyJoin(
                s.Table, other.Table, Indexes(s, on), Indexes(other, rightOn), Indexes(s, by), Indexes(other, rightBy),
                Threshold(a, 4), Flag(a, 6, "fuzzy_join", "all"), Flag(a, 7, "fuzzy_join", "left"));
        });
        Add("dedupe", ["on?", "threshold?", "by?", "keep?", "mark?"], (s, a) =>
        {
            var on = Arg(a, 1) is null ? Enumerable.Range(0, s.Table.Columns.Count).ToList() : Indexes(s, Columns(s, a, 1, "dedupe"));
            if (on.Count == 0)
            {
                return s.Table;
            }

            string keep = OptionalText(a, 4, "dedupe", "keep") is { } side ? Choice(side, ["first", "last"], "dedupe", "keep") : "first";
            return Matching.Dedupe(
                s.Table, on, Arg(a, 3) is null ? [] : Indexes(s, Columns(s, a, 3, "dedupe")),
                Threshold(a, 2), keep == "last", Flag(a, 5, "dedupe", "mark"));
        });
        Add("asof_join", ["other", "on", "right_on?", "by?", "direction?", "within?"], (s, a) =>
        {
            var other = Plain(Arg(a, 1), "the table to join");
            string on = s.Column(Text(a, 2, "asof_join", "on"), "asof_join");
            string rightOn = other.Column(OptionalText(a, 3, "asof_join", "right_on") ?? on, "asof_join", "in the other table ");
            var by = Arg(a, 4) is null ? [] : Columns(s, a, 4, "asof_join");
            var rightBy = by.Count == 0 ? [] : Columns(other, a, 4, "asof_join", "in the other table ");
            if (by.Contains(on) || rightBy.Contains(rightOn))
            {
                throw new SinewPluginException("a column cannot be in both on and by");
            }

            string direction = OptionalText(a, 5, "asof_join", "direction") is { } way ? Choice(way, ["earlier", "later", "nearest"], "asof_join", "direction") : "earlier";
            return Matching.AsofJoin(s.Table, other.Table, s.IndexOf(on), other.IndexOf(rightOn), Indexes(s, by), Indexes(other, rightBy), direction, Arg(a, 6));
        });
    }

    /// <summary>A plain table. A styled one is refused, because its styling would be lost without a word.</summary>
    private static Styled Plain(object? value, string what = "this") => value switch
    {
        SinewTable table => new Styled { Table = table },
        SinewObject { Kind: Styled.Kind } => throw new SinewPluginException($"{what} is already styled; shape the data before styling it, or take the plain table back with tables.rows"),
        null => throw new SinewPluginException($"{what} needs to be a table"),
        _ => throw new SinewPluginException($"{what} needs to be a table, but got a {Data.TypeName(value)}"),
    };

    private static List<int> Indexes(Styled s, List<string> columns) => [.. columns.Select(s.IndexOf)];

    private static double Threshold(IReadOnlyList<object?> a, int index)
        => (double)(OptionalNumber(a, index, "threshold") switch
        {
            null => 0.9m,
            > 0 and <= 1 and var t => t,
            _ => throw new SinewPluginException("threshold must be above 0 and at most 1, such as 0.9"),
        });

    private static decimal? OptionalNumber(IReadOnlyList<object?> a, int index, string parameter) => Arg(a, index) switch
    {
        null => null,
        var v when Data.Number(v) is decimal d => d,
        var other => throw new SinewPluginException($"{parameter} must be a number, not a {Data.TypeName(other)}"),
    };

    private static Rule MakeRule(Styled s, IReadOnlyList<object?> a, string function, string defaultBackground)
    {
        string column = s.Column(Text(a, 1, function, "column"), function);
        string? background = OptionalText(a, 5, function, "background") is { } bg ? Palette.Parse(bg, function) : null;
        string? color = OptionalText(a, 6, function, "color") is { } fg ? Palette.Parse(fg, function) : null;
        bool bold = Flag(a, 7, function, "bold");
        if (background is null && color is null && !bold)
        {
            background = defaultBackground;
        }

        return new Rule(column, Arg(a, 2), Arg(a, 3), Arg(a, 4), background, color, bold, Flag(a, 8, function, "row"));
    }

    private static object? Arg(IReadOnlyList<object?> a, int index) => index < a.Count ? a[index] switch
    {
        SinewQuantity q => q.Value,
        var v => v,
    } : null;

    private static string Text(IReadOnlyList<object?> a, int index, string function, string parameter)
        => OptionalText(a, index, function, parameter) ?? throw new SinewPluginException($"{parameter} is missing");

    private static string? OptionalText(IReadOnlyList<object?> a, int index, string function, string parameter) => Arg(a, index) switch
    {
        null => null,
        string text => text,
        var other => throw new SinewPluginException($"{parameter} must be text, not a {Data.TypeName(other)}"),
    };

    private static bool Flag(IReadOnlyList<object?> a, int index, string function, string parameter) => Arg(a, index) switch
    {
        null => false,
        bool b => b,
        var other => throw new SinewPluginException($"{parameter} must be true or false, not a {Data.TypeName(other)}"),
    };

    private static int? OptionalWhole(IReadOnlyList<object?> a, int index, string function, string parameter, int min, int max) => Arg(a, index) switch
    {
        null => null,
        decimal d when d == Math.Floor(d) && d >= min && d <= max => (int)d,
        var other => throw new SinewPluginException($"{parameter} must be a whole number from {min} to {max}"),
    };

    private static string Choice(string value, string[] choices, string function, string parameter)
        => choices.Contains(value) ? value : throw new SinewPluginException($"{parameter} must be one of {string.Join(", ", choices.Select(c => $"\"{c}\""))}");

    /// <summary>A column named as text, or several as a list of texts.</summary>
    private static List<string> Columns(Styled s, IReadOnlyList<object?> a, int index, string function, string where = "")
    {
        var names = Arg(a, index) switch
        {
            string one => [one],
            System.Collections.IEnumerable list => list.Cast<object?>().Select(c => c as string
                ?? throw new SinewPluginException($"name columns as text, such as [\"total\", \"orders\"]")).ToList(),
            null => throw new SinewPluginException($"give the columns, as text such as \"total\" or a list such as [\"total\", \"orders\"]"),
            var other => throw new SinewPluginException($"name columns as text, such as \"total\", not a {Data.TypeName(other)}"),
        };
        if (names.Count == 0)
        {
            throw new SinewPluginException("give at least one column");
        }

        return [.. names.Select(n => s.Column(n, function, where)).Distinct()];
    }

    private static List<string> NumberColumns(Styled s, IReadOnlyList<object?> a, int index, string function)
    {
        var columns = Columns(s, a, index, function);
        foreach (string column in columns)
        {
            string type = s.Table.Columns[s.IndexOf(column)].Type;
            if (type is not ("number" or "float"))
            {
                throw new SinewPluginException($"'{column}' is a {type} column, and this works only on numbers");
            }
        }

        return columns;
    }
}
