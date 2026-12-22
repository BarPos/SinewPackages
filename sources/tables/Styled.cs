using BarPos.Sinew.Sdk;

namespace SinewPlugins.Tables;

/// <summary>
/// A styled table: the rows as they came in, and the choices made about how they look. It travels to Sinew and
/// back as plain data inside a <see cref="SinewObject"/>, so the plugin keeps no state between calls.
/// </summary>
public sealed class Styled
{
    public const string Kind = "styled_table";

    public required SinewTable Table { get; init; }

    public string? Title { get; set; }

    public string? Subtitle { get; set; }

    public string? Source { get; set; }

    /// <summary>Footnotes: the text, and the column whose header carries the mark (null for a note on the whole table).</summary>
    public List<(string Text, string? Column)> Notes { get; } = [];

    public Dictionary<string, string> Labels { get; } = [];

    public List<(string Label, List<string> Columns)> Spanners { get; } = [];

    public HashSet<string> Hidden { get; } = [];

    /// <summary>The column order, when columns were moved.</summary>
    public List<string>? Order { get; set; }

    public Dictionary<string, NumberStyle> Formats { get; } = [];

    public string? GroupBy { get; set; }

    public string? Subtotals { get; set; }

    public TotalsRow? Totals { get; set; }

    public bool Stripe { get; set; }

    /// <summary>Columns coloured by value, and the colour ramp.</summary>
    public Dictionary<string, string> Scales { get; } = [];

    public List<Rule> Rules { get; } = [];

    /// <summary>Columns with a bar in each cell, and the bar colour.</summary>
    public Dictionary<string, string> Bars { get; } = [];

    public HashSet<string> Sparks { get; } = [];

    public Dictionary<string, string> Aligns { get; } = [];

    public Dictionary<string, int> Widths { get; } = [];

    public HashSet<string> Wraps { get; } = [];

    public int? PageRows { get; set; }

    public int IndexOf(string column)
    {
        for (int i = 0; i < Table.Columns.Count; i++)
        {
            if (Table.Columns[i].Name == column)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The column's name, or an error that lists the columns there are.</summary>
    public string Column(string name, string function)
    {
        if (IndexOf(name) >= 0)
        {
            return name;
        }

        var names = Table.Columns.Select(c => c.Name).ToList();
        string? close = names.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
            ?? names.FirstOrDefault(n => Distance(n, name) <= Math.Max(1, name.Length / 3));
        throw new SinewPluginException(close is not null
            ? $"there is no column '{name}'; did you mean '{close}'?"
            : $"there is no column '{name}'; the columns are {string.Join(", ", names)}");
    }

    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (int j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1));
            }
        }

        return d[a.Length, b.Length];
    }

    public SinewObject ToObject() => new(Kind, ToData());

    public Dictionary<string, object?> ToData()
    {
        var data = new Dictionary<string, object?>
        {
            ["table"] = Table,
            ["title"] = Title,
            ["subtitle"] = Subtitle,
            ["source"] = Source,
            ["notes"] = Notes.Select(n => (object?)new Dictionary<string, object?> { ["text"] = n.Text, ["column"] = n.Column }).ToList(),
            ["labels"] = Labels.ToDictionary(l => l.Key, l => (object?)l.Value),
            ["spanners"] = Spanners.Select(s => (object?)new Dictionary<string, object?> { ["label"] = s.Label, ["columns"] = s.Columns.Cast<object?>().ToList() }).ToList(),
            ["hidden"] = Hidden.Cast<object?>().ToList(),
            ["order"] = Order?.Cast<object?>().ToList(),
            ["formats"] = Formats.ToDictionary(f => f.Key, f => (object?)f.Value.ToData()),
            ["group_by"] = GroupBy,
            ["subtotals"] = Subtotals,
            ["totals"] = Totals?.ToData(),
            ["stripe"] = Stripe,
            ["scales"] = Scales.ToDictionary(s => s.Key, s => (object?)s.Value),
            ["rules"] = Rules.Select(r => (object?)r.ToData()).ToList(),
            ["bars"] = Bars.ToDictionary(b => b.Key, b => (object?)b.Value),
            ["sparks"] = Sparks.Cast<object?>().ToList(),
            ["aligns"] = Aligns.ToDictionary(a => a.Key, a => (object?)a.Value),
            ["widths"] = Widths.ToDictionary(w => w.Key, w => (object?)(decimal)w.Value),
            ["wraps"] = Wraps.Cast<object?>().ToList(),
            ["page_rows"] = PageRows is int rows ? (decimal)rows : null,
        };
        return data;
    }

    /// <summary>A table, or a styled table, as the first argument of every function.</summary>
    public static Styled From(object? value, string function) => value switch
    {
        SinewTable table => new Styled { Table = table },
        SinewObject { Kind: Kind, Data: IReadOnlyDictionary<string, object?> data } => FromData(data),
        SinewObject other => throw new SinewPluginException($"this needs a table, but got a {other.Kind.Replace('_', ' ')}"),
        null => throw new SinewPluginException("this needs a table"),
        _ => throw new SinewPluginException($"this needs a table, but got a {Data.TypeName(value)}"),
    };

    private static Styled FromData(IReadOnlyDictionary<string, object?> data)
    {
        var styled = new Styled
        {
            Table = data.GetValueOrDefault("table") as SinewTable ?? throw new SinewPluginException("this styled table has no rows"),
            Title = data.GetValueOrDefault("title") as string,
            Subtitle = data.GetValueOrDefault("subtitle") as string,
            Source = data.GetValueOrDefault("source") as string,
            GroupBy = data.GetValueOrDefault("group_by") as string,
            Subtotals = data.GetValueOrDefault("subtotals") as string,
            Totals = Data.Record(data, "totals") is { } totals ? TotalsRow.FromData(totals) : null,
            Stripe = data.GetValueOrDefault("stripe") is true,
            PageRows = data.GetValueOrDefault("page_rows") is decimal rows ? (int)rows : null,
            Order = data.GetValueOrDefault("order") is null ? null : Data.Texts(data, "order"),
        };
        foreach (var note in Data.Records(data, "notes"))
        {
            styled.Notes.Add(((string?)note.GetValueOrDefault("text") ?? "", note.GetValueOrDefault("column") as string));
        }

        foreach (var spanner in Data.Records(data, "spanners"))
        {
            styled.Spanners.Add(((string?)spanner.GetValueOrDefault("label") ?? "", Data.Texts(spanner, "columns")));
        }

        foreach (var (key, value) in Data.Record(data, "labels") ?? new Dictionary<string, object?>())
        {
            styled.Labels[key] = value as string ?? "";
        }

        foreach (var (key, value) in Data.Record(data, "formats") ?? new Dictionary<string, object?>())
        {
            if (value is IReadOnlyDictionary<string, object?> format)
            {
                styled.Formats[key] = NumberStyle.FromData(format);
            }
        }

        foreach (var rule in Data.Records(data, "rules"))
        {
            styled.Rules.Add(Rule.FromData(rule));
        }

        Copy(Data.Record(data, "scales"), styled.Scales);
        Copy(Data.Record(data, "bars"), styled.Bars);
        Copy(Data.Record(data, "aligns"), styled.Aligns);
        foreach (var (key, value) in Data.Record(data, "widths") ?? new Dictionary<string, object?>())
        {
            styled.Widths[key] = value is decimal d ? (int)d : 0;
        }

        styled.Hidden.UnionWith(Data.Texts(data, "hidden"));
        styled.Sparks.UnionWith(Data.Texts(data, "sparks"));
        styled.Wraps.UnionWith(Data.Texts(data, "wraps"));
        return styled;
    }

    private static void Copy(IReadOnlyDictionary<string, object?>? from, Dictionary<string, string> to)
    {
        foreach (var (key, value) in from ?? new Dictionary<string, object?>())
        {
            to[key] = value as string ?? "";
        }
    }
}

/// <summary>How a number column is written: <c>number</c>, <c>plain</c>, <c>currency</c>, <c>percent</c>, <c>compact</c>, <c>scientific</c> or <c>date</c>.</summary>
public sealed record NumberStyle(string Style, int? Places, string? Pattern)
{
    public Dictionary<string, object?> ToData() => new()
    {
        ["style"] = Style,
        ["places"] = Places is int p ? (decimal)p : null,
        ["pattern"] = Pattern,
    };

    public static NumberStyle FromData(IReadOnlyDictionary<string, object?> data) => new(
        data.GetValueOrDefault("style") as string ?? "number",
        data.GetValueOrDefault("places") is decimal p ? (int)p : null,
        data.GetValueOrDefault("pattern") as string);
}

/// <summary>A row of totals at the bottom: which columns, how they are summed, and the label.</summary>
public sealed record TotalsRow(List<string>? Columns, string Function, string Label)
{
    public Dictionary<string, object?> ToData() => new()
    {
        ["columns"] = Columns?.Cast<object?>().ToList(),
        ["function"] = Function,
        ["label"] = Label,
    };

    public static TotalsRow FromData(IReadOnlyDictionary<string, object?> data) => new(
        data.GetValueOrDefault("columns") is null ? null : Data.Texts(data, "columns"),
        data.GetValueOrDefault("function") as string ?? "sum",
        data.GetValueOrDefault("label") as string ?? "Total");
}

/// <summary>A highlight or bold rule: cells of a column that are above, below or equal to a value.</summary>
public sealed record Rule(string Column, object? Above, object? Below, object? EqualTo, string? Background, string? Color, bool Bold, bool Row)
{
    public bool Matches(object? value)
    {
        if (value is null)
        {
            return false;
        }

        if (EqualTo is not null && !Data.Same(value, EqualTo))
        {
            return false;
        }

        if (Above is not null && !(Data.Compare(value, Above) is > 0))
        {
            return false;
        }

        if (Below is not null && !(Data.Compare(value, Below) is < 0))
        {
            return false;
        }

        return true;
    }

    public Dictionary<string, object?> ToData() => new()
    {
        ["column"] = Column,
        ["above"] = Above,
        ["below"] = Below,
        ["equals"] = EqualTo,
        ["background"] = Background,
        ["color"] = Color,
        ["bold"] = Bold,
        ["row"] = Row,
    };

    public static Rule FromData(IReadOnlyDictionary<string, object?> data) => new(
        data.GetValueOrDefault("column") as string ?? "",
        data.GetValueOrDefault("above"),
        data.GetValueOrDefault("below"),
        data.GetValueOrDefault("equals"),
        data.GetValueOrDefault("background") as string,
        data.GetValueOrDefault("color") as string,
        data.GetValueOrDefault("bold") is true,
        data.GetValueOrDefault("row") is true);
}

/// <summary>Reading the plain data Sinew hands back.</summary>
internal static class Data
{
    public static IReadOnlyDictionary<string, object?>? Record(IReadOnlyDictionary<string, object?> data, string key)
        => data.GetValueOrDefault(key) as IReadOnlyDictionary<string, object?>;

    public static IEnumerable<IReadOnlyDictionary<string, object?>> Records(IReadOnlyDictionary<string, object?> data, string key)
        => data.GetValueOrDefault(key) is System.Collections.IEnumerable list and not string
            ? list.OfType<IReadOnlyDictionary<string, object?>>()
            : [];

    public static List<string> Texts(IReadOnlyDictionary<string, object?> data, string key)
        => data.GetValueOrDefault(key) is System.Collections.IEnumerable list and not string ? [.. list.OfType<string>()] : [];

    public static string TypeName(object? value) => value switch
    {
        null => "missing value",
        string => "text",
        decimal => "number",
        double => "float",
        bool => "bool",
        DateOnly => "date",
        DateTime => "datetime",
        SinewQuantity => "number",
        IReadOnlyDictionary<string, object?> => "record",
        System.Collections.IEnumerable => "list",
        _ => value.GetType().Name,
    };

    public static decimal? Number(object? value) => value switch
    {
        decimal d => d,
        double f when double.IsFinite(f) && Math.Abs(f) < 7.9e28 => (decimal)f,
        SinewQuantity q => q.Value,
        int i => i,
        long l => l,
        _ => null,
    };

    public static int? Compare(object? a, object? b)
    {
        if (Number(a) is decimal m && Number(b) is decimal n)
        {
            return m.CompareTo(n);
        }

        return (a, b) switch
        {
            (DateOnly x, DateOnly y) => x.CompareTo(y),
            (DateTime x, DateTime y) => x.CompareTo(y),
            (DateTime x, DateOnly y) => x.CompareTo(y.ToDateTime(TimeOnly.MinValue)),
            (DateOnly x, DateTime y) => x.ToDateTime(TimeOnly.MinValue).CompareTo(y),
            (string x, string y) => string.CompareOrdinal(x, y),
            _ => (int?)null,
        };
    }

    public static bool Same(object? a, object? b) => Compare(a, b) == 0 || Equals(a, b);
}
