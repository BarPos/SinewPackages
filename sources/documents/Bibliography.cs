using System.Globalization;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>A BibTeX entry: its type, key and fields, with BibTeX markup taken out of the values.</summary>
public sealed record BibEntry(string Type, string Key, IReadOnlyDictionary<string, string> Fields)
{
    public string? this[string field] => Fields.TryGetValue(field, out string? value) ? value : null;

    /// <summary>The authors' (or else editors') family names.</summary>
    public IReadOnlyList<(string Family, string Given)> Authors
        => [.. (this["author"] ?? this["editor"] ?? "").Split(" and ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Name)];

    private static (string Family, string Given) Name(string name)
    {
        int comma = name.IndexOf(',');
        if (comma >= 0)
        {
            return (name[..comma].Trim(), name[(comma + 1)..].Trim());
        }

        int space = name.LastIndexOf(' ');
        return space < 0 ? (name, "") : (name[(space + 1)..], name[..space]);
    }
}

/// <summary>
/// A BibTeX file, for the writers that format citations themselves (HTML and Word); PDF goes through Typst,
/// which reads the file on its own. Styles: ieee (numbers in brackets) and the author–year styles apa,
/// chicago-author-date and harvard.
/// </summary>
public sealed class Bibliography
{
    private readonly Dictionary<string, BibEntry> entries = new(StringComparer.Ordinal);
    private readonly List<string> cited = [];

    public Bibliography(string text, string style)
    {
        Style = style;
        foreach (var entry in Parse(text))
        {
            entries[entry.Key] = entry;
        }
    }

    public string Style { get; }

    public bool Numeric => Style == "ieee";

    public bool Has(string key) => entries.ContainsKey(key);

    public IEnumerable<string> Keys => entries.Keys;

    /// <summary>Notes a citation, in the order the document cites them, and returns how it reads in the text.</summary>
    public string Cite(string key)
    {
        if (!entries.TryGetValue(key, out var entry))
        {
            throw new SinewPluginException($"the bibliography has no entry '{key}'" + (Options.Near(key, entries.Keys) is { } near ? $"; did you mean '{near}'?" : ""));
        }

        if (!cited.Contains(key))
        {
            cited.Add(key);
        }

        if (Numeric)
        {
            return "[" + (cited.IndexOf(key) + 1).ToString(CultureInfo.InvariantCulture) + "]";
        }

        var authors = entry.Authors;
        string who = authors.Count switch
        {
            0 => entry["title"] ?? key,
            1 => authors[0].Family,
            2 => $"{authors[0].Family} {(Style == "apa" ? "&" : "and")} {authors[1].Family}",
            _ => authors[0].Family + " et al.",
        };
        string year = entry["year"] ?? "n.d.";
        return Style == "chicago-author-date" ? $"({who} {year})" : $"({who}, {year})";
    }

    /// <summary>The cited entries as the list at the end reads them: the label ("[1]" or none) and the text runs.</summary>
    public IEnumerable<(string? Label, string Key, IReadOnlyList<(string Text, bool Italic)> Runs)> List()
    {
        var keys = Numeric ? cited : [.. cited.OrderBy(k => entries[k].Authors.FirstOrDefault().Family ?? entries[k]["title"], StringComparer.OrdinalIgnoreCase).ThenBy(k => entries[k]["year"])];
        for (int i = 0; i < keys.Count; i++)
        {
            yield return (Numeric ? $"[{i + 1}]" : null, keys[i], Format(entries[keys[i]]));
        }
    }

    private List<(string, bool)> Format(BibEntry e)
    {
        var runs = new List<(string, bool)>();
        var authors = e.Authors;
        string year = e["year"] ?? "n.d.";
        string? title = e["title"];
        string? container = e["journal"] ?? e["booktitle"];
        bool book = e.Type is "book" or "phdthesis" or "mastersthesis" or "manual" or "techreport";
        string Initials(string given) => string.Join(" ", given.Split(' ', '-', StringSplitOptions.RemoveEmptyEntries).Select(g => g[0] + "."));

        if (Numeric)
        {
            var list = authors.Select(a => (a.Given.Length > 0 ? Initials(a.Given) + " " : "") + a.Family).ToList();
            string names = list.Count <= 1 ? string.Concat(list) : string.Join(", ", list[..^1]) + (list.Count > 2 ? ", and " : " and ") + list[^1];
            runs.Add((names.Length > 0 ? names + ", " : "", false));
            if (book)
            {
                runs.Add((title ?? "", true));
                runs.Add(($". {Join(": ", e["address"], e["publisher"] ?? e["school"] ?? e["institution"])}, {year}.", false));
            }
            else
            {
                runs.Add(($"“{title},” ", false));
                if (container is not null)
                {
                    runs.Add(((e.Type == "inproceedings" ? "in " : "") + container, true));
                }

                runs.Add(($"{Prefixed(", vol. ", e["volume"])}{Prefixed(", no. ", e["number"])}{Prefixed(", pp. ", e["pages"])}, {year}.", false));
            }
        }
        else
        {
            var list = authors.Select(a => a.Family + (a.Given.Length > 0 ? ", " + Initials(a.Given) : "")).ToList();
            string names = list.Count <= 1 ? string.Concat(list) : string.Join(", ", list[..^1]) + (Style == "apa" ? ", & " : " and ") + list[^1];
            runs.Add(($"{names} ({year}). ", false));
            if (book)
            {
                runs.Add((title ?? "", true));
                runs.Add(($". {Join(": ", e["address"], e["publisher"] ?? e["school"] ?? e["institution"])}.", false));
            }
            else
            {
                runs.Add(($"{title}. ", false));
                if (container is not null)
                {
                    runs.Add(((e.Type == "inproceedings" ? "In " : "") + container, true));
                }

                runs.Add(($"{Prefixed(", ", e["volume"])}{Prefixed("(", e["number"], ")")}{Prefixed(", ", e["pages"])}.", false));
            }
        }

        if (e["doi"] is { } doi)
        {
            runs.Add((" https://doi.org/" + doi, false));
        }
        else if (e["url"] is { } url)
        {
            runs.Add((" " + url, false));
        }

        return runs;
    }

    private static string Prefixed(string prefix, string? value, string suffix = "") => value is null ? "" : prefix + value + suffix;

    private static string Join(string glue, params string?[] parts) => string.Join(glue, parts.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>The entries of a BibTeX file; @string, @comment and @preamble are skipped.</summary>
    public static List<BibEntry> Parse(string text)
    {
        var result = new List<BibEntry>();
        int i = 0;
        while ((i = text.IndexOf('@', i)) >= 0)
        {
            int open = text.IndexOfAny(['{', '('], i);
            if (open < 0)
            {
                break;
            }

            string type = text[(i + 1)..open].Trim().ToLowerInvariant();
            int close = Matching(text, open);
            string body = text[(open + 1)..close];
            i = close + 1;
            if (type is "string" or "comment" or "preamble" || type.Length == 0 || !type.All(char.IsAsciiLetter))
            {
                continue;
            }

            int comma = body.IndexOf(',');
            if (comma < 0)
            {
                continue;
            }

            string key = body[..comma].Trim();
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int at = comma + 1;
            while (at < body.Length)
            {
                int eq = body.IndexOf('=', at);
                if (eq < 0)
                {
                    break;
                }

                string name = body[at..eq].Trim().TrimStart(',').Trim().ToLowerInvariant();
                int start = eq + 1;
                while (start < body.Length && char.IsWhiteSpace(body[start]))
                {
                    start++;
                }

                string value;
                if (start < body.Length && body[start] == '{')
                {
                    int end = Matching(body, start);
                    value = body[(start + 1)..end];
                    at = end + 1;
                }
                else if (start < body.Length && body[start] == '"')
                {
                    int end = start + 1;
                    int depth = 0;
                    while (end < body.Length && !(body[end] == '"' && depth == 0))
                    {
                        depth += body[end] == '{' ? 1 : body[end] == '}' ? -1 : 0;
                        end++;
                    }

                    value = body[(start + 1)..Math.Min(end, body.Length)];
                    at = end + 1;
                }
                else
                {
                    int end = body.IndexOf(',', start);
                    end = end < 0 ? body.Length : end;
                    value = body[start..end].Trim();
                    at = end;
                }

                if (name.Length > 0)
                {
                    fields[name] = Clean(value);
                }

                int next = body.IndexOf(',', at);
                at = next < 0 ? body.Length : next + 1;
            }

            result.Add(new BibEntry(type, key, fields));
        }

        return result;
    }

    private static int Matching(string text, int open)
    {
        char o = text[open], c = o == '{' ? '}' : ')';
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
            }
            else if (text[i] == o)
            {
                depth++;
            }
            else if (text[i] == c && --depth == 0)
            {
                return i;
            }
        }

        return text.Length - 1;
    }

    private static readonly Dictionary<string, string> Accents = new(StringComparer.Ordinal)
    {
        ["'"] = "\u0301", ["`"] = "\u0300", ["^"] = "\u0302", ["\""] = "\u0308", ["~"] = "\u0303",
        ["c"] = "\u0327", ["k"] = "\u0328", ["v"] = "\u030C", ["u"] = "\u0306", ["H"] = "\u030B", ["."] = "\u0307", ["="] = "\u0304",
    };

    private static readonly Dictionary<string, string> Letters = new(StringComparer.Ordinal)
    {
        ["l"] = "ł", ["L"] = "Ł", ["o"] = "ø", ["O"] = "Ø", ["ss"] = "ß", ["ae"] = "æ", ["AE"] = "Æ", ["aa"] = "å", ["AA"] = "Å", ["i"] = "ı",
    };

    /// <summary>A field without BibTeX markup: braces, accents written as \'e, \&amp;, ~ and --.</summary>
    public static string Clean(string value)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\' && i + 1 < value.Length)
            {
                char n = value[i + 1];
                if (Accents.TryGetValue(n.ToString(), out string? mark) && (!char.IsAsciiLetter(n) || (i + 2 < value.Length && !char.IsAsciiLetter(value[i + 2]))))
                {
                    int j = i + 2;
                    while (j < value.Length && value[j] is '{' or ' ')
                    {
                        j++;
                    }

                    if (j < value.Length)
                    {
                        char letter = value[j] == '\\' && j + 1 < value.Length && value[j + 1] == 'i' ? 'i' : value[j];
                        if (value[j] == '\\')
                        {
                            j++;
                        }

                        sb.Append((letter + mark).Normalize(NormalizationForm.FormC));
                        i = j;
                        while (i + 1 < value.Length && value[i + 1] == '}')
                        {
                            i++;
                        }

                        continue;
                    }
                }

                int k = i + 1;
                while (k < value.Length && char.IsAsciiLetter(value[k]))
                {
                    k++;
                }

                string word = value[(i + 1)..k];
                if (Letters.TryGetValue(word, out string? letterText))
                {
                    sb.Append(letterText);
                    i = k - 1;
                    if (i + 1 < value.Length && value[i + 1] == ' ')
                    {
                        i++; // the space ends the command, as in \l ukasz
                    }

                    continue;
                }

                if (word.Length == 0)
                {
                    sb.Append(n);
                    i++;
                    continue;
                }

                // an unknown command such as \emph: keep what it applies to
                i = k - 1;
                continue;
            }

            switch (c)
            {
                case '{' or '}':
                    break;
                case '~':
                    sb.Append('\u00A0');
                    break;
                case '-' when i + 1 < value.Length && value[i + 1] == '-':
                    sb.Append('–');
                    i += i + 2 < value.Length && value[i + 2] == '-' ? 2 : 1;
                    break;
                case '\n' or '\r' or '\t':
                    if (sb.Length > 0 && sb[^1] != ' ')
                    {
                        sb.Append(' ');
                    }

                    break;
                default:
                    if (!(c == ' ' && sb.Length > 0 && sb[^1] == ' '))
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.ToString().Trim();
    }
}
