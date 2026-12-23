using System.Globalization;
using System.Numerics;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Tables;

/// <summary>
/// How alike two texts are, from 0 to 1: one minus the edits it takes to turn one into the other (a letter added,
/// removed, changed, or swapped with its neighbour), as a share of the longer text. Capital letters, accents,
/// punctuation and extra spaces do not count, and the words may come in another order.
/// </summary>
internal sealed class Phrase
{
    private readonly string _text;
    private readonly string _sorted;
    private readonly ulong _letters;

    private Phrase(string text)
    {
        _text = text;
        _sorted = string.Join(' ', text.Split(' ').Order(StringComparer.Ordinal));
        foreach (char c in text)
        {
            _letters |= 1UL << (c % 64);
        }
    }

    public static Phrase From(string text) => new(Simplify(text));

    public bool IsEmpty => _text.Length == 0;

    /// <summary>The score, or 0 when it is below <paramref name="least"/>.</summary>
    public static double Score(Phrase a, Phrase b, double least)
    {
        if (a.IsEmpty || b.IsEmpty)
        {
            return 0;
        }

        if (a._sorted == b._sorted)
        {
            return 1;
        }

        int longer = Math.Max(a._text.Length, b._text.Length);
        int most = (int)Math.Floor(((1 - least) * longer) + 1e-9);

        // cheap reasons to give up: too different in length, or in the letters they use (an edit changes at most two)
        if (Math.Abs(a._text.Length - b._text.Length) > most || BitOperations.PopCount(a._letters ^ b._letters) > 2 * most)
        {
            return 0;
        }

        int edits = Edits(a._text, b._text, most);
        if (a._sorted != a._text || b._sorted != b._text)
        {
            edits = Math.Min(edits, Edits(a._sorted, b._sorted, most));
        }

        return edits > most ? 0 : 1 - ((double)edits / longer);
    }

    /// <summary>The number of edits between two texts, or more than <paramref name="most"/> when it takes more.</summary>
    private static int Edits(string a, string b, int most)
    {
        var before = new int[b.Length + 1];
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            // only cells within "most" of the diagonal can still give a good enough answer
            int from = Math.Max(1, i - most);
            int to = Math.Min(b.Length, i + most);
            Array.Fill(current, most + 1);
            current[0] = i;
            int best = from == 1 ? i : most + 1;
            for (int j = from; j <= to; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int edits = Math.Min(Math.Min(previous[j], current[j - 1]) + 1, previous[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    edits = Math.Min(edits, before[j - 2] + 1);
                }

                current[j] = edits;
                best = Math.Min(best, edits);
            }

            if (best > most)
            {
                return most + 1;
            }

            (before, previous, current) = (previous, current, before);
        }

        return previous[b.Length];
    }

    private static string Simplify(string text)
    {
        string lower = text.Trim().ToLowerInvariant();

        // in an address every character counts
        if (lower.Contains('@') && !lower.Contains(' '))
        {
            return lower;
        }

        var sb = new StringBuilder();
        foreach (char c in lower)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '.' or '\'' or '’')
            {
                continue;
            }

            if (Plain.TryGetValue(c, out string? letters))
            {
                sb.Append(letters);
            }
            else if (char.IsLetterOrDigit(c) || char.IsSurrogate(c))
            {
                sb.Append(c);
            }
            else if (sb.Length > 0 && sb[^1] != ' ')
            {
                sb.Append(' ');
            }
        }

        string simple = sb.ToString().Trim();
        return simple.Length > 0 ? simple : lower;
    }

    /// <summary>
    /// Latin letters with an accent, by the letter under it. Plugins run without the system's Unicode library, so
    /// .NET cannot take the accents off by itself.
    /// </summary>
    private static readonly Dictionary<char, string> Plain = Letters(
        ("a", "àáâãäåāăąǎạảấầẩẫậắằẳẵặ"),
        ("c", "çćĉċč"),
        ("d", "ď"),
        ("e", "èéêëēĕėęěẹẻẽếềểễệ"),
        ("g", "ĝğġģǧ"),
        ("h", "ĥ"),
        ("i", "ìíîïĩīĭįǐỉị"),
        ("j", "ĵ"),
        ("k", "ķ"),
        ("l", "ĺļľ"),
        ("n", "ñńņň"),
        ("o", "òóôõöōŏőǒọỏốồổỗộớờởỡợ"),
        ("r", "ŕŗř"),
        ("s", "śŝşšș"),
        ("t", "ţťț"),
        ("u", "ùúûüũūŭůűųǔụủứừửữự"),
        ("w", "ŵ"),
        ("y", "ýÿŷỳỵỷỹ"),
        ("z", "źżž"),
        ("l", "ł"),
        ("o", "ø"),
        ("d", "đ"),
        ("i", "ı"),
        ("ss", "ß"),
        ("ae", "æ"),
        ("oe", "œ"));

    private static Dictionary<char, string> Letters(params (string Plain, string Accented)[] groups)
        => groups.SelectMany(g => g.Accented.Select(c => (c, g.Plain))).ToDictionary(p => p.c, p => p.Plain);
}

/// <summary>Joins and duplicates by likeness, and joins by the nearest earlier or later value.</summary>
internal static class Matching
{
    /// <summary>The columns two rows are compared on, ready to compare.</summary>
    private sealed class Keys(SinewTable table, List<int> on, List<int> by)
    {
        private readonly object?[][] _values = [.. table.Rows.Select(r => on.Select(i => r[i] is string text ? Phrase.From(text) : r[i]).ToArray())];

        /// <summary>Rows with the same values in the by columns; only those are compared.</summary>
        public string[] Blocks { get; } = [.. table.Rows.Select(r => Data.Key(by.Select(i => r[i])))];

        /// <summary>The mean score of the columns, or 0 when it is below the threshold.</summary>
        public static double Score(Keys left, int a, Keys right, int b, double threshold)
        {
            var x = left._values[a];
            var y = right._values[b];

            // with the other columns at 1, this is the least a column can score
            double least = Math.Max(0, 1 - (x.Length * (1 - threshold)));
            double sum = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double score = (x[i], y[i]) switch
                {
                    (null, _) or (_, null) => 0,
                    (Phrase p, Phrase q) => Phrase.Score(p, q, least),
                    var (p, q) => Data.Same(p, q) ? 1 : 0,
                };
                if (score < least - 1e-9)
                {
                    return 0;
                }

                sum += score;
            }

            double mean = sum / x.Length;
            return mean >= threshold - 1e-9 ? mean : 0;
        }
    }

    public static SinewTable FuzzyJoin(SinewTable left, SinewTable right, List<int> on, List<int> rightOn, List<int> by, List<int> rightBy, double threshold, bool all, bool keepLeft)
    {
        // the right key columns come along under another name, to show what each row was matched with
        var kept = Enumerable.Range(0, right.Columns.Count).Where(i => !rightBy.Contains(i)).ToList();
        List<SinewColumn> columns =
        [
            .. left.Columns,
            .. kept.Select(i => rightOn.Contains(i) ? right.Columns[i] with { Name = right.Columns[i].Name + "_match" } : right.Columns[i]),
            new SinewColumn("score", "number"),
        ];
        NoClash(columns);

        var leftKeys = new Keys(left, on, by);
        var rightKeys = new Keys(right, rightOn, rightBy);
        var blocks = Enumerable.Range(0, right.Rows.Count).ToLookup(i => rightKeys.Blocks[i]);
        var found = new List<(int Row, double Score)>[left.Rows.Count];
        Parallel.For(0, left.Rows.Count, a =>
        {
            var matches = new List<(int Row, double Score)>();
            double least = threshold;
            foreach (int b in blocks[leftKeys.Blocks[a]])
            {
                double score = Keys.Score(leftKeys, a, rightKeys, b, least);
                if (score <= 0)
                {
                    continue;
                }

                if (all)
                {
                    matches.Add((b, score));
                }
                else if (matches.Count == 0 || score > matches[0].Score)
                {
                    matches = [(b, score)];
                    least = score;
                    if (score >= 1)
                    {
                        break;
                    }
                }
            }

            found[a] = [.. matches.OrderByDescending(m => m.Score)];
        });

        var rows = new List<IReadOnlyList<object?>>();
        for (int a = 0; a < found.Length; a++)
        {
            foreach (var (b, score) in found[a])
            {
                rows.Add([.. left.Rows[a], .. kept.Select(i => right.Rows[b][i]), Rounded(score)]);
            }

            if (keepLeft && found[a].Count == 0)
            {
                rows.Add([.. left.Rows[a], .. kept.Select(_ => (object?)null), null]);
            }
        }

        return new SinewTable(columns, rows);
    }

    /// <summary>
    /// Keeps one row of every set of rows that are alike. Each row is compared with the rows kept so far and joins
    /// the most alike, so a set never drifts away from the row that stands for it.
    /// </summary>
    public static SinewTable Dedupe(SinewTable table, List<int> on, List<int> by, double threshold, bool keepLast, bool mark)
    {
        List<SinewColumn> columns = [.. table.Columns, new SinewColumn(mark ? "duplicate_of" : "matches", "number"), new SinewColumn("score", "number")];
        NoClash(columns);

        int n = table.Rows.Count;
        var keys = new Keys(table, on, by);
        var keepers = new Dictionary<string, List<int>>();
        var keeper = new int[n];
        var scores = new double[n];
        foreach (int row in keepLast ? Enumerable.Range(0, n).Reverse() : Enumerable.Range(0, n))
        {
            if (!keepers.TryGetValue(keys.Blocks[row], out var candidates))
            {
                keepers[keys.Blocks[row]] = candidates = [];
            }

            (keeper[row], double best) = (row, 0);
            foreach (int candidate in candidates)
            {
                double score = Keys.Score(keys, row, keys, candidate, Math.Max(threshold, best));
                if (score > best)
                {
                    (keeper[row], best) = (candidate, score);
                    if (best >= 1)
                    {
                        break;
                    }
                }
            }

            scores[row] = best;
            if (keeper[row] == row)
            {
                candidates.Add(row);
            }
        }

        var rows = new List<IReadOnlyList<object?>>();
        var sets = Enumerable.Range(0, n).ToLookup(i => keeper[i]);
        for (int i = 0; i < n; i++)
        {
            bool stays = keeper[i] == i;
            if (mark)
            {
                rows.Add([.. table.Rows[i], stays ? null : (decimal)(keeper[i] + 1), stays ? null : Rounded(scores[i])]);
            }
            else if (stays)
            {
                var others = sets[i].Where(o => o != i).ToList();
                rows.Add([.. table.Rows[i], (decimal)(others.Count + 1), others.Count == 0 ? null : Rounded(others.Min(o => scores[o]))]);
            }
        }

        return new SinewTable(columns, rows);
    }

    /// <summary>Every left row, with the right row of the same group whose value is nearest in the direction asked for.</summary>
    public static SinewTable AsofJoin(SinewTable left, SinewTable right, int on, int rightOn, List<int> by, List<int> rightBy, string direction, object? within)
    {
        static string Sort(string type) => type switch
        {
            "number" or "float" => "numbers",
            "date" or "datetime" => "dates",
            _ => type,
        };
        string leftSort = Sort(left.Columns[on].Type);
        string rightSort = Sort(right.Columns[rightOn].Type);
        if (leftSort is not ("numbers" or "dates") || leftSort != rightSort)
        {
            throw new SinewPluginException($"on needs dates or numbers in both tables, but '{left.Columns[on].Name}' is a {left.Columns[on].Type} column and '{right.Columns[rightOn].Name}' in the other table is a {right.Columns[rightOn].Type} column");
        }

        if (leftSort == "numbers" && left.Columns[on].Unit != right.Columns[rightOn].Unit)
        {
            throw new SinewPluginException($"'{left.Columns[on].Name}' is in {left.Columns[on].Unit ?? "no unit"} and '{right.Columns[rightOn].Name}' in the other table is in {right.Columns[rightOn].Unit ?? "no unit"}; convert one of them first");
        }

        decimal? reach = within is null ? null : Reach(within, leftSort == "dates");
        var kept = Enumerable.Range(0, right.Columns.Count).Where(i => !rightBy.Contains(i)).ToList();
        List<SinewColumn> columns =
        [
            .. left.Columns,
            .. kept.Select(i => i == rightOn ? right.Columns[i] with { Name = right.Columns[i].Name + "_match" } : right.Columns[i]),
        ];
        NoClash(columns);

        // in order; rows with the same value stay in the order they came
        var groups = right.Rows.Select(r => (Row: r, At: Position(r[rightOn]))).Where(r => r.At is not null)
            .GroupBy(r => Data.Key(rightBy.Select(i => r.Row[i])))
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.At).ToList());

        var rows = new List<IReadOnlyList<object?>>();
        foreach (var row in left.Rows)
        {
            IReadOnlyList<object?>? match = null;
            if (Position(row[on]) is decimal at && groups.TryGetValue(Data.Key(by.Select(i => row[i])), out var candidates))
            {
                // the last row at or before the value, and the first at or after it
                int earlier = Count(candidates, at, orEqual: true) - 1;
                int later = Count(candidates, at, orEqual: false);
                decimal? back = earlier >= 0 ? at - candidates[earlier].At : null;
                decimal? ahead = later < candidates.Count ? candidates[later].At - at : null;
                bool useEarlier = direction switch
                {
                    "earlier" => true,
                    "later" => false,
                    _ => back is not null && (ahead is null || back <= ahead),
                };
                decimal? distance = useEarlier ? back : ahead;
                if (distance is not null && (reach is null || distance <= reach))
                {
                    match = candidates[useEarlier ? earlier : later].Row;
                }
            }

            rows.Add([.. row, .. kept.Select(i => match?[i])]);
        }

        return new SinewTable(columns, rows);
    }

    /// <summary>How many candidates come before a value (or are equal to it).</summary>
    private static int Count(List<(IReadOnlyList<object?> Row, decimal? At)> candidates, decimal at, bool orEqual)
    {
        int low = 0;
        int high = candidates.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (candidates[middle].At < at || (orEqual && candidates[middle].At == at))
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>A number, or a date in days.</summary>
    private static decimal? Position(object? value) => value switch
    {
        DateOnly date => date.DayNumber,
        DateTime time => (decimal)time.Ticks / TimeSpan.TicksPerDay,
        _ => Data.Number(value),
    };

    private static readonly Dictionary<string, TimeSpan> TimeUnits = new()
    {
        ["d"] = TimeSpan.FromDays(1),
        ["h"] = TimeSpan.FromHours(1),
        ["min"] = TimeSpan.FromMinutes(1),
        ["s"] = TimeSpan.FromSeconds(1),
        ["ms"] = TimeSpan.FromMilliseconds(1),
    };

    /// <summary>The farthest a match may be: a number, or for dates a duration, which Sinew passes as text such as <c>1 d 6 h</c>.</summary>
    private static decimal Reach(object within, bool dates)
    {
        decimal? reach = within is string text && dates ? Days(text) : Data.Number(within);
        return reach is >= 0 ? reach.Value : throw new SinewPluginException(dates
            ? "within must be a duration such as 2 days or 30 min, or a number of days"
            : "within must be a number from 0");
    }

    private static decimal? Days(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        decimal days = 0;
        for (int i = 0; i < parts.Length; i += 2)
        {
            if (i + 1 >= parts.Length || !TimeUnits.TryGetValue(parts[i + 1], out var unit)
                || !decimal.TryParse(parts[i], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal number))
            {
                return null;
            }

            days += number * unit.Ticks / TimeSpan.TicksPerDay;
        }

        return parts.Length == 0 ? null : days;
    }

    private static object Rounded(double score) => Math.Round((decimal)score, 3);

    private static void NoClash(List<SinewColumn> columns)
    {
        if (columns.GroupBy(c => c.Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new SinewPluginException($"the result would have two columns named '{twice.Key}'; rename one of them or leave it out first");
        }
    }
}
