using BarPos.Sinew.Sdk;

namespace SinewPlugins.Tables;

/// <summary>
/// Publication-ready tables. Every function takes a table or a styled table first, so they chain with |:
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
    }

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
    private static List<string> Columns(Styled s, IReadOnlyList<object?> a, int index, string function)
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

        return [.. names.Select(n => s.Column(n, function)).Distinct()];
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
