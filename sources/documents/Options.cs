using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>The options after <c>save "file" with { … }</c>, checked once for every writer.</summary>
public sealed class Options
{
    public static readonly string[] Templates = ["article", "report", "letter", "memo"];

    public static readonly string[] Papers = ["a4", "a5", "a3", "us-letter", "us-legal"];

    public static readonly string[] CitationStyles = ["ieee", "apa", "chicago-author-date", "harvard"];

    private static readonly string[] Known =
    [
        "title", "subtitle", "author", "date", "abstract", "template", "paper", "orientation", "margin", "columns",
        "font", "size", "lang", "toc", "numbering", "title_page", "header", "footer", "page_numbers",
        "bibliography", "style", "to", "from", "subject", "signature", "sources", "typst",
    ];

    public string? Title { get; private set; }

    public string? Subtitle { get; private set; }

    public IReadOnlyList<string> Authors { get; private set; } = [];

    public string? Date { get; private set; }

    public string? Abstract { get; private set; }

    public string Template { get; private set; } = "article";

    public string Paper { get; private set; } = "a4";

    public bool Landscape { get; private set; }

    /// <summary>The page margin in millimetres.</summary>
    public double Margin { get; private set; } = 25;

    public int Columns { get; private set; } = 1;

    public string? Font { get; private set; }

    /// <summary>The body text size in points.</summary>
    public double Size { get; private set; } = 11;

    public string Lang { get; private set; } = "en";

    public bool Toc { get; private set; }

    public bool Numbering { get; private set; } = true;

    public bool TitlePage { get; private set; }

    public string? Header { get; private set; }

    public string? Footer { get; private set; }

    public bool PageNumbers { get; private set; } = true;

    /// <summary>A BibTeX file, already a full path.</summary>
    public string? Bibliography { get; private set; }

    public string Style { get; private set; } = "ieee";

    public IReadOnlyList<string> To { get; private set; } = [];

    public IReadOnlyList<string> From { get; private set; } = [];

    public string? Subject { get; private set; }

    public string? Signature { get; private set; }

    /// <summary>Whether to end with the list of sources the report was read from.</summary>
    public bool Sources { get; private set; } = true;

    /// <summary>A Typst program to use instead of the bundled one.</summary>
    public string? Typst { get; private set; }

    public static Options Read(IReadOnlyDictionary<string, object?> options, SinewDocument document, string path)
    {
        foreach (string key in options.Keys)
        {
            if (!Known.Contains(key))
            {
                string? near = Near(key, Known);
                throw new SinewPluginException($"documents have no option '{key}'"
                    + (near is null ? $"; the options are {string.Join(", ", Known)}" : $"; did you mean '{near}'?"));
            }
        }

        var o = new Options { Title = document.Title.Length > 0 ? document.Title : null };
        string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        o.Title = Text(options, "title") ?? o.Title;
        o.Subtitle = Text(options, "subtitle");
        o.Authors = Texts(options, "author");
        o.Date = options.TryGetValue("date", out object? date) ? date switch
        {
            null => null,
            DateOnly d => d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture),
            DateTime dt => dt.ToString("d MMMM yyyy", CultureInfo.InvariantCulture),
            string s => s,
            bool b => b ? DateTime.Today.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : null,
            _ => throw new SinewPluginException("date: must be a date, a text or true for today"),
        } : null;
        o.Abstract = Text(options, "abstract");
        o.Template = Choice(options, "template", Templates) ?? "article";
        o.Paper = Choice(options, "paper", Papers) ?? "a4";
        o.Landscape = (Choice(options, "orientation", ["portrait", "landscape"]) ?? "portrait") == "landscape";
        if (options.TryGetValue("margin", out object? margin) && margin is not null)
        {
            o.Margin = Length(margin, "margin");
        }

        o.Columns = (int)(Number(options, "columns", 1, 3) ?? 1);
        o.Font = Text(options, "font");
        o.Size = Number(options, "size", 6, 24) ?? 11;
        o.Lang = Text(options, "lang") ?? "en";
        if (o.Lang.Length is < 2 or > 3 || !o.Lang.All(char.IsAsciiLetterLower))
        {
            throw new SinewPluginException($"lang: must be a two-letter language code such as \"en\" or \"pl\", not \"{o.Lang}\"");
        }

        bool report = o.Template == "report";
        bool letter = o.Template is "letter" or "memo";
        o.Toc = Flag(options, "toc") ?? report;
        o.Numbering = Flag(options, "numbering") ?? !letter;
        o.TitlePage = Flag(options, "title_page") ?? report;
        o.Header = Text(options, "header");
        o.Footer = Text(options, "footer");
        o.PageNumbers = Flag(options, "page_numbers") ?? !letter;
        if (Text(options, "bibliography") is { } bib)
        {
            string full = FindFile(bib, folder);
            if (!File.Exists(full))
            {
                throw new SinewPluginException($"bibliography: there is no file {bib}");
            }

            o.Bibliography = full;
        }

        o.Style = Choice(options, "style", CitationStyles) ?? "ieee";
        o.To = Texts(options, "to");
        o.From = Texts(options, "from");
        o.Subject = Text(options, "subject");
        o.Signature = Text(options, "signature");
        o.Sources = Flag(options, "sources") ?? true;
        o.Typst = Text(options, "typst");
        return o;
    }

    /// <summary>
    /// A file named relative to the folder sinew runs in, as for read, or else to the saved file's folder or a
    /// folder above it (scripts often save into out/ next to their data).
    /// </summary>
    private static string FindFile(string name, string outputFolder)
    {
        string first = Path.GetFullPath(name);
        if (File.Exists(first) || Path.IsPathRooted(name))
        {
            return first;
        }

        for (var dir = new DirectoryInfo(outputFolder); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return first;
    }

    /// <summary>Paper sizes in millimetres, portrait.</summary>
    public (double Width, double Height) PaperSize()
    {
        var (w, h) = Paper switch
        {
            "a5" => (148.0, 210.0),
            "a3" => (297.0, 420.0),
            "us-letter" => (215.9, 279.4),
            "us-legal" => (215.9, 355.6),
            _ => (210.0, 297.0),
        };
        return Landscape ? (h, w) : (w, h);
    }

    private static string? Text(IReadOnlyDictionary<string, object?> options, string name) => options.TryGetValue(name, out object? value)
        ? value switch
        {
            null => null,
            string s => s,
            _ => throw new SinewPluginException($"{name}: must be a text"),
        }
        : null;

    private static List<string> Texts(IReadOnlyDictionary<string, object?> options, string name) => options.TryGetValue(name, out object? value)
        ? value switch
        {
            null => [],
            string s => [.. s.Split('\n')],
            IEnumerable<object?> list => [.. list.Select(i => i as string ?? throw new SinewPluginException($"{name}: must be a text or a list of texts"))],
            _ => throw new SinewPluginException($"{name}: must be a text or a list of texts"),
        }
        : [];

    private static bool? Flag(IReadOnlyDictionary<string, object?> options, string name) => options.TryGetValue(name, out object? value)
        ? value switch
        {
            null => null,
            bool b => b,
            _ => throw new SinewPluginException($"{name}: must be true or false"),
        }
        : null;

    private static double? Number(IReadOnlyDictionary<string, object?> options, string name, double min, double max)
    {
        if (!options.TryGetValue(name, out object? value) || value is null)
        {
            return null;
        }

        double number = value switch
        {
            decimal d => (double)d,
            double f => f,
            _ => throw new SinewPluginException($"{name}: must be a number"),
        };
        return number < min || number > max
            ? throw new SinewPluginException($"{name}: must be between {min} and {max}")
            : number;
    }

    private static string? Choice(IReadOnlyDictionary<string, object?> options, string name, string[] choices)
    {
        string? value = Text(options, name);
        if (value is null || choices.Contains(value))
        {
            return value;
        }

        string? near = Near(value, choices);
        throw new SinewPluginException($"{name}: \"{value}\" is not one of {string.Join(", ", choices.Select(c => $"\"{c}\""))}"
            + (near is null ? "" : $"; did you mean \"{near}\"?"));
    }

    /// <summary>A length such as "2.5cm", "1in", "20mm" or "72pt", in millimetres; a plain number is millimetres.</summary>
    public static double Length(object value, string name)
    {
        if (value is decimal d)
        {
            return (double)d;
        }

        if (value is double f)
        {
            return f;
        }

        if (value is string s)
        {
            s = s.Trim();
            int split = s.Length;
            while (split > 0 && char.IsAsciiLetter(s[split - 1]))
            {
                split--;
            }

            if (double.TryParse(s[..split].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            {
                double? mm = s[split..] switch
                {
                    "mm" or "" => number,
                    "cm" => number * 10,
                    "in" => number * 25.4,
                    "pt" => number * 25.4 / 72,
                    _ => null,
                };
                if (mm is double ok && ok >= 0 && ok <= 100)
                {
                    return ok;
                }
            }
        }

        throw new SinewPluginException($"{name}: must be a length such as \"2.5cm\", \"1in\" or \"20mm\"");
    }

    /// <summary>The choice nearest to a misspelt word, when one is close.</summary>
    public static string? Near(string word, IEnumerable<string> choices)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        foreach (string choice in choices)
        {
            int distance = Distance(word, choice);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = choice;
            }
        }

        return bestDistance <= Math.Max(1, word.Length / 3) ? best : null;
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int previous = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int current = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = current;
            }
        }

        return row[b.Length];
    }
}
