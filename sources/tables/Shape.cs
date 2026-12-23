using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Tables;

/// <summary>
/// The functions that make new tables from plain ones: rollup, crosstab, transpose and split_rows. They return
/// ordinary tables, so Sinew's verbs and the styling functions both work on the result.
/// </summary>
internal static class Shape
{
    /// <summary>More columns than this is a wrong argument, not a table someone reads.</summary>
    private const int MaxColumns = 1000;

    /// <summary>One aggregated column of a rollup: which column it reads, how, and what it is called.</summary>
    public sealed record Measure(string Function, int Index, string Name);

    /// <summary>
    /// Groups by every column of <paramref name="by"/> and adds the subtotals: each level for a rollup, and every
    /// combination for a cube. <c>level</c> says how many of the by columns a row adds up over.
    /// </summary>
    public static SinewTable Rollup(SinewTable table, List<int> by, List<Measure> measures, bool count, bool cube, string? label)
    {
        var columns = by.Select(i => label is null ? table.Columns[i] : new SinewColumn(table.Columns[i].Name, "text")).ToList();
        columns.AddRange(measures.Select(m => Aggregates.Result(table.Columns[m.Index], m.Function) with { Name = m.Name }));
        if (count)
        {
            columns.Add(new SinewColumn("count", "number"));
        }

        columns.Add(new SinewColumn("level", "number"));
        Distinct(columns);

        var rows = new List<IReadOnlyList<object?>>();
        var keys = new object?[by.Count];
        var totalled = new bool[by.Count];

        void Add(List<IReadOnlyList<object?>> group)
        {
            var row = new List<object?>();
            for (int i = 0; i < by.Count; i++)
            {
                row.Add(label is null ? (totalled[i] ? null : keys[i])
                    : totalled[i] ? label
                    : keys[i] is null ? null : Layout.Format(keys[i]!, table.Columns[by[i]], null));
            }

            row.AddRange(measures.Select(m => Aggregates.Compute(m.Function, table.Columns[m.Index], group.Select(r => r[m.Index]))));
            if (count)
            {
                row.Add((decimal)group.Count);
            }

            row.Add((decimal)totalled.Count(t => t));
            rows.Add(row);
        }

        void Level(int depth, List<IReadOnlyList<object?>> group)
        {
            if (depth == by.Count)
            {
                Add(group);
                return;
            }

            totalled[depth] = false;
            foreach (var part in group.GroupBy(r => Data.Key(r[by[depth]])))
            {
                keys[depth] = part.First()[by[depth]];
                Level(depth + 1, [.. part]);
            }

            // the rows that add up over this column: with cube still split by the columns after it
            if (cube)
            {
                totalled[depth] = true;
                Level(depth + 1, group);
            }
            else
            {
                Array.Fill(totalled, true, depth, by.Count - depth);
                Add(group);
            }

            Array.Fill(totalled, false, depth, by.Count - depth);
        }

        Level(0, [.. table.Rows]);
        return new SinewTable(columns, rows);
    }

    /// <summary>One row per value of the row columns, one column per value of <paramref name="across"/>.</summary>
    public static SinewTable Crosstab(SinewTable table, List<int> down, int across, int? values, string function, string? percent, bool margins)
    {
        var headers = table.Rows.Select(r => r[across]).DistinctBy(Data.Key)
            .Order(Comparer<object?>.Create(Data.Order)).ToList();
        if (headers.Count > MaxColumns)
        {
            throw new SinewPluginException($"'{table.Columns[across].Name}' has {headers.Count} different values, and each would be a column; the most is {MaxColumns}");
        }

        var source = values is int v ? table.Columns[v] : new SinewColumn("count", "number");
        object? Value(IEnumerable<IReadOnlyList<object?>> rows) => values is int index
            ? Aggregates.Compute(function, source, rows.Select(r => r[index]))
            : (decimal)rows.Count();

        var groups = table.Rows.GroupBy(r => Data.Key(down.Select(i => r[i]))).Select(g => g.ToList()).ToList();
        var byHeader = headers.Select(Data.Key).ToList();
        var columnRows = table.Rows.ToLookup(r => Data.Key(r[across]));

        var cell = values is null ? new SinewColumn("", "number") : Aggregates.Result(source, function);
        if (percent is not null)
        {
            cell = new SinewColumn("", source.Type);
        }

        var columns = down.Select(i => table.Columns[i]).ToList();
        if (margins)
        {
            // the bottom row says Total in the first column, so that column holds text
            columns[0] = new SinewColumn(columns[0].Name, "text");
        }

        columns.AddRange(headers.Select(h => cell with { Name = h is null ? "missing" : Layout.Format(h, table.Columns[across], null) }));
        if (margins)
        {
            columns.Add(cell with { Name = "Total" });
        }

        Distinct(columns);

        object? grand = Value(table.Rows);
        var columnTotals = byHeader.Select(h => Value(columnRows[h])).ToList();
        object? Share(object? value, object? rowTotal, object? columnTotal) => percent switch
        {
            "row" => Aggregates.Share(value, rowTotal),
            "col" => Aggregates.Share(value, columnTotal),
            "all" => Aggregates.Share(value, grand),
            _ => value,
        };

        var rows = new List<IReadOnlyList<object?>>();
        foreach (var group in groups)
        {
            var parts = group.ToLookup(r => Data.Key(r[across]));
            object? rowTotal = Value(group);
            var row = down.Select((i, at) => margins && at == 0 && group[0][i] is { } first ? Layout.Format(first, table.Columns[i], null) : group[0][i]).ToList();
            row.AddRange(byHeader.Select((h, c) => Share(Value(parts[h]), rowTotal, columnTotals[c])));
            if (margins)
            {
                row.Add(Share(rowTotal, rowTotal, grand));
            }

            rows.Add(row);
        }

        if (margins && groups.Count > 0)
        {
            List<object?> row = ["Total", .. down.Skip(1).Select(_ => (object?)null)];
            row.AddRange(columnTotals.Select(total => Share(total, grand, total)));
            row.Add(Share(grand, grand, grand));
            rows.Add(row);
        }

        return new SinewTable(columns, rows);
    }

    /// <summary>Rows become columns: the values of one column are the new headers, and the other column names the new first column.</summary>
    public static SinewTable Transpose(SinewTable table, int names, string into)
    {
        if (table.Rows.Count > MaxColumns)
        {
            throw new SinewPluginException($"each row becomes a column, and this table has {table.Rows.Count} rows; the most is {MaxColumns}");
        }

        var rest = Enumerable.Range(0, table.Columns.Count).Where(i => i != names).ToList();
        var parts = rest.Select(i => table.Columns[i]).ToList();

        // values that share a type and unit stay values; a mix can only be text
        bool same = parts.Count > 0 && parts.All(c => c.Type == parts[0].Type && c.Unit == parts[0].Unit);
        int? places = same && parts.All(c => c.Places == parts[0].Places) ? parts[0].Places : null;
        var cell = same ? new SinewColumn("", parts[0].Type, parts[0].Unit, places) : new SinewColumn("", "text");

        var columns = new List<SinewColumn> { new(into, "text") };
        foreach (var row in table.Rows)
        {
            columns.Add(cell with
            {
                Name = row[names] is { } name
                    ? Layout.Format(name, table.Columns[names], null)
                    : throw new SinewPluginException($"'{table.Columns[names].Name}' names the new columns, but it has a missing value; fill it first"),
            });
        }

        var repeated = columns.GroupBy(c => c.Name).FirstOrDefault(g => g.Count() > 1);
        if (repeated is not null)
        {
            throw new SinewPluginException(columns.Skip(1).Count(c => c.Name == repeated.Key) > 1
                ? $"'{table.Columns[names].Name}' names the new columns, but \"{repeated.Key}\" is in it more than once"
                : $"the result would have two columns named '{repeated.Key}'; choose another name for the first one with into:");
        }

        var rows = rest.Select(i => (IReadOnlyList<object?>)
        [
            table.Columns[i].Name,
            .. table.Rows.Select(r => same || r[i] is null ? r[i] : Layout.Format(r[i]!, table.Columns[i], null)),
        ]).ToList();
        return new SinewTable(columns, rows);
    }

    /// <summary>One row per piece of a text column (or per item of a list column); the other columns repeat.</summary>
    public static SinewTable SplitRows(SinewTable table, int column, string separator)
    {
        var info = table.Columns[column];
        var rows = new List<IReadOnlyList<object?>>();
        foreach (var row in table.Rows)
        {
            var pieces = row[column] switch
            {
                null => [],
                string text => text.Split(separator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Cast<object?>().ToList(),
                System.Collections.IEnumerable list => list.Cast<object?>().ToList(),
                _ => throw new SinewPluginException($"'{info.Name}' is a {info.Type} column, and this splits text or lists"),
            };

            // a row with nothing to split stays, so no other values are lost
            foreach (object? piece in pieces.DefaultIfEmpty(null))
            {
                var copy = row.ToList();
                copy[column] = piece;
                rows.Add(copy);
            }
        }

        var types = rows.Select(r => r[column]).OfType<object>().Select(Data.TypeName).Distinct().ToList();
        string type = types is [var only and ("number" or "float" or "bool" or "date" or "datetime")] ? only : "text";
        var columns = table.Columns.ToList();
        columns[column] = new SinewColumn(info.Name, type);
        return new SinewTable(columns, rows);
    }

    /// <summary>An error when two columns of a result would have the same name.</summary>
    public static void Distinct(IEnumerable<SinewColumn> columns)
    {
        if (columns.GroupBy(c => c.Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new SinewPluginException($"the result would have two columns named '{twice.Key}'; rename one of them first");
        }
    }
}

/// <summary>Sums, means and the like of a column's values, leaving missing values out.</summary>
internal static class Aggregates
{
    /// <summary>The column a function gives: its type and unit, and its places when they still fit.</summary>
    public static SinewColumn Result(SinewColumn column, string function) => function switch
    {
        "count" => new SinewColumn(column.Name, "number"),
        "mean" or "median" => column with { Places = null },
        _ => column,
    };

    public static object? Compute(string function, SinewColumn column, IEnumerable<object?> values)
    {
        var known = values.Where(v => v is not null).ToList();
        if (function == "count")
        {
            return (decimal)known.Count;
        }

        if (function is "min" or "max")
        {
            return known.Count == 0 ? null
                : known.Aggregate((a, b) => Data.Order(b, a) is var order && (function == "min" ? order < 0 : order > 0) ? b : a);
        }

        if (column.Type == "float")
        {
            var floats = known.Select(v => v is double f ? f : (double)(Data.Number(v) ?? 0)).ToList();
            return function switch
            {
                "sum" => floats.Sum(),
                _ when floats.Count == 0 => null,
                "mean" => floats.Average(),
                _ => Middle([.. floats.Order()], (a, b) => (a + b) / 2),
            };
        }

        var numbers = known.Select(Data.Number).OfType<decimal>().ToList();
        try
        {
            return function switch
            {
                "sum" => numbers.Sum(),
                _ when numbers.Count == 0 => null,
                "mean" => numbers.Sum() / numbers.Count,
                _ => Middle([.. numbers.Order()], (a, b) => (a + b) / 2),
            };
        }
        catch (OverflowException)
        {
            throw new SinewPluginException($"the {function} of '{column.Name}' is too large");
        }
    }

    /// <summary>A part of a total, from 0 to 1; missing when there is no total.</summary>
    public static object? Share(object? value, object? total) => (value, total) switch
    {
        (decimal v, decimal t) => t == 0 ? null : v / t,
        (double v, double t) => t == 0 ? null : v / t,
        _ => null,
    };

    private static T Middle<T>(List<T> sorted, Func<T, T, T> between)
        => sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : between(sorted[(sorted.Count / 2) - 1], sorted[sorted.Count / 2]);
}
