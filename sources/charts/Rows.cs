using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Charts;

/// <summary>The rows a mark gets: one column per channel, named after it, and facet when the chart has small multiples.</summary>
public sealed class Input(SinewTable table)
{
    public SinewTable Table { get; } = table;

    public int Count => Table.Rows.Count;

    public bool Has(string channel) => Index(channel) >= 0;

    public int Index(string channel)
    {
        for (int i = 0; i < Table.Columns.Count; i++)
        {
            if (Table.Columns[i].Name == channel)
            {
                return i;
            }
        }

        return -1;
    }

    public SinewColumn? Column(string channel) => Index(channel) is int i and >= 0 ? Table.Columns[i] : null;

    public object? Get(int row, string channel) => Index(channel) is int i and >= 0 && i < Table.Rows[row].Count ? Table.Rows[row][i] : null;

    /// <summary>The row's facet and colour, which every layer keeps.</summary>
    public (object? Facet, object? Color) Keys(int row) => (Get(row, "facet"), Get(row, "color"));

    /// <summary>The channel as a number: numbers, and dates as days.</summary>
    public double? Number(int row, string channel) => Values.ToDouble(Get(row, channel));

    public bool IsNumeric(string channel) => Column(channel)?.Type is "number" or "float" or "date" or "datetime";

    /// <summary>Rows grouped by facet, x (when categorical) and colour, in the order they first appear.</summary>
    public List<Group> Groups(params string[] by)
    {
        var groups = new List<Group>();
        var index = new Dictionary<string, Group>(StringComparer.Ordinal);
        for (int r = 0; r < Count; r++)
        {
            var key = by.Select(c => Get(r, c)).ToArray();
            string text = string.Join('\u001f', key.Select(Values.Key));
            if (!index.TryGetValue(text, out var group))
            {
                group = new Group(key, []);
                index[text] = group;
                groups.Add(group);
            }

            group.Rows.Add(r);
        }

        return groups;
    }

    /// <summary>The distinct colours, in the order they appear.</summary>
    public List<object?> Colors()
    {
        if (!Has("color"))
        {
            return [null];
        }

        var seen = new List<object?>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int r = 0; r < Count; r++)
        {
            var c = Get(r, "color");
            if (keys.Add(Values.Key(c)))
            {
                seen.Add(c);
            }
        }

        return seen;
    }
}

public sealed record Group(object?[] Key, List<int> Rows);

/// <summary>A table a mark returns: columns added by name and type, rows added in order.</summary>
public sealed class Output
{
    private readonly List<SinewColumn> _columns = [];
    private readonly List<IReadOnlyList<object?>> _rows = [];

    /// <summary>A column typed like one of the input's, keeping its unit.</summary>
    public Output Like(string name, SinewColumn? like) => Add(new SinewColumn(name, like?.Type ?? "text", like?.Unit, like?.Places));

    public Output Add(SinewColumn column)
    {
        _columns.Add(column);
        return this;
    }

    public Output Number(string name, string? unit = null) => Add(new SinewColumn(name, "number", unit));

    public Output Text(string name) => Add(new SinewColumn(name, "text"));

    public void Row(params object?[] cells) => _rows.Add(cells);

    public int Count => _rows.Count;

    public SinewTable Table() => new(_columns, _rows);
}

public static class Values
{
    public static double? ToDouble(object? value) => value switch
    {
        decimal d => (double)d,
        double f when double.IsFinite(f) => f,
        DateOnly d => d.DayNumber,
        DateTime dt => dt.Ticks / (double)TimeSpan.TicksPerDay,
        SinewQuantity q => (double)q.Value,
        int i => i,
        long l => l,
        _ => null,
    };

    /// <summary>A number back in the type of a column: a date (or a date-time when it has a time of day), or a number.</summary>
    public static object? FromDouble(double value, SinewColumn? like)
    {
        if (!double.IsFinite(value))
        {
            return null;
        }

        switch (like?.Type)
        {
            case "date" or "datetime":
            {
                long ticks = (long)Math.Round(value * TimeSpan.TicksPerDay);
                ticks = Math.Clamp(ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks);
                var dt = new DateTime(ticks);
                return like.Type == "date" && dt.TimeOfDay == TimeSpan.Zero ? DateOnly.FromDateTime(dt) : dt;
            }

            case "float":
                return value;
            default:
                return Math.Abs(value) < 7.9e27 ? Math.Round((decimal)value, 10) : null;
        }
    }

    /// <summary>The column type a mark's output keeps when it mixes dates and date-times.</summary>
    public static SinewColumn? AsDateTime(SinewColumn? like) => like?.Type == "date" ? like with { Type = "datetime" } : like;

    public static string Key(object? value) => value switch
    {
        null => "\0",
        string s => "t" + s,
        _ => "v" + Convert.ToString(ToDouble(value) ?? (object)value, CultureInfo.InvariantCulture),
    };
}
