using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>The options after <c>save "file" with { … }</c>, checked once for every writer.</summary>
public sealed class Options
{
    public static readonly string[] Templates = ["article", "report", "letter", "memo", "invoice"];

    public static readonly string[] Papers = ["a4", "a5", "a3", "us-letter", "us-legal"];

    /// <summary>The PDF standards an archive or accessibility rule asks for, as Typst names them.</summary>
    public static readonly string[] PdfStandards = ["a-1b", "a-1a", "a-2b", "a-2u", "a-2a", "a-3b", "a-3u", "a-3a", "a-4", "ua-1"];

    private static readonly string[] Known =
    [
        "title", "subtitle", "author", "date", "abstract", "template", "paper", "orientation", "margin", "columns",
        "font", "size", "lang", "toc", "numbering", "title_page", "header", "footer", "page_numbers",
        "list_of_figures", "list_of_tables", "list_of_listings", "bibliography", "style", "to", "from", "subject", "signature",
        "number", "due", "tax", "payment", "sources", "fonts", "reference", "data", "maths", "charts", "interactive", "pdf_standard", "typst",
    ];

    public string? Title { get; private set; }

    public string? Subtitle { get; private set; }

    public IReadOnlyList<string> Authors { get; private set; } = [];

    /// <summary>The date as it is printed.</summary>
    public string? Date { get; private set; }

    /// <summary>The date itself, when it was given as one.</summary>
    public DateOnly? Day { get; private set; }

    public string? Abstract { get; private set; }

    /// <summary>The built-in layout: one of <see cref="Templates"/>.</summary>
    /// <summary>Whether tables take the text's whole width, as an invoice's do.</summary>
    public bool WideTables => Template == "invoice";

    public string Template { get; private set; } = "article";

    /// <summary>The project's own template files by extension: .typ for PDF, .docx for the Word formats, .css for web pages.</summary>
    public IReadOnlyDictionary<string, string> TemplateFiles { get; private set; } = new Dictionary<string, string>();

    /// <summary>What a project template gets besides the usual options: the record in <c>data:</c>.</summary>
    public object? Data { get; private set; }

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

    /// <summary>Whether a web page keeps the contents beside the text.</summary>
    public bool SideToc { get; private set; }

    /// <summary>The lists after the contents: figures, tables, listings.</summary>
    public IReadOnlyList<string> Lists { get; private set; } = [];

    public bool Numbering { get; private set; } = true;

    public bool TitlePage { get; private set; }

    public string? Header { get; private set; }

    public string? Footer { get; private set; }

    public bool PageNumbers { get; private set; } = true;

    /// <summary>The BibTeX (.bib) and Hayagriva (.yml, .yaml) files, already full paths.</summary>
    public IReadOnlyList<string> Bibliography { get; private set; } = [];

    /// <summary>The citation style: a name Typst knows, or the full path of a .csl file.</summary>
    public string Style { get; private set; } = "ieee";

    public IReadOnlyList<string> To { get; private set; } = [];

    public IReadOnlyList<string> From { get; private set; } = [];

    public string? Subject { get; private set; }

    public string? Signature { get; private set; }

    /// <summary>An invoice's number.</summary>
    public string? Number { get; private set; }

    /// <summary>When an invoice is due, as it is printed.</summary>
    public string? Due { get; private set; }

    /// <summary>The tax on an invoice's lines in percent, for lines without a rate of their own.</summary>
    public decimal? Tax { get; private set; }

    /// <summary>How to pay an invoice, such as a bank account.</summary>
    public IReadOnlyList<string> Payment { get; private set; } = [];

    /// <summary>Whether to end with the list of sources the report was read from.</summary>
    public bool Sources { get; private set; } = true;

    /// <summary>Folders with the project's own fonts.</summary>
    public IReadOnlyList<string> Fonts { get; private set; } = [];

    /// <summary>Draw formulas as pictures even where the format has maths of its own.</summary>
    public bool MathPictures { get; private set; }

    /// <summary>Keep charts as pictures in Word files, as Sinew draws them.</summary>
    public bool ChartPictures { get; private set; }

    /// <summary>Whether tables on a web page can be sorted and searched, which needs a script in it.</summary>
    public bool Interactive { get; private set; }

    /// <summary>The PDF standard to keep to, such as a-2b, or null.</summary>
    public string? PdfStandard { get; private set; }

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
        o.Lang = Text(options, "lang") ?? "en";
        if (o.Lang.Length is < 2 or > 3 || !o.Lang.All(char.IsAsciiLetterLower))
        {
            throw new SinewPluginException($"lang: must be a two-letter language code such as \"en\" or \"pl\", not \"{o.Lang}\"");
        }

        o.Title = Text(options, "title") ?? o.Title;
        o.Subtitle = Text(options, "subtitle");
        o.Authors = Texts(options, "author");
        (o.Date, o.Day) = DateOf(options, "date", o.Lang);
        (o.Due, _) = DateOf(options, "due", o.Lang);
        o.Abstract = Text(options, "abstract");
        o.ReadTemplate(options, folder);
        o.Paper = Choice(options, "paper", Papers) ?? "a4";
        o.Landscape = (Choice(options, "orientation", ["portrait", "landscape"]) ?? "portrait") == "landscape";
        if (options.TryGetValue("margin", out object? margin) && margin is not null)
        {
            o.Margin = Length(margin, "margin");
        }

        o.Columns = (int)(NumberOf(options, "columns", 1, 3) ?? 1);
        o.Font = Text(options, "font");
        o.Size = NumberOf(options, "size", 6, 24) ?? 11;
        bool report = o.Template == "report";
        bool letter = o.Template is "letter" or "memo" or "invoice";
        if (options.TryGetValue("toc", out object? toc) && toc is string where)
        {
            o.SideToc = where == "side" ? true : where == "top" ? false : throw new SinewPluginException($"toc: must be true, false, \"top\" or \"side\", not \"{where}\"");
            o.Toc = true;
        }
        else
        {
            o.Toc = Flag(options, "toc") ?? report;
        }

        o.Lists = [.. new[] { DocListOf.Figures, DocListOf.Tables, DocListOf.Listings }.Where(kind => Flag(options, "list_of_" + kind) == true)];
        o.Numbering = Flag(options, "numbering") ?? !letter;
        o.TitlePage = Flag(options, "title_page") ?? report;
        o.Header = Text(options, "header");
        o.Footer = Text(options, "footer");
        o.PageNumbers = Flag(options, "page_numbers") ?? !letter;
        o.Bibliography = BibliographyFiles([.. Texts(options, "bibliography"), .. OwnParts.BibliographyFiles(document.Blocks)], folder);
        o.Style = CitationStyle(Text(options, "style") ?? "ieee", folder);
        o.To = Texts(options, "to");
        o.From = Texts(options, "from");
        o.Subject = Text(options, "subject");
        o.Signature = Text(options, "signature");
        o.Sources = Flag(options, "sources") ?? true;
        o.Number = options.TryGetValue("number", out object? number) && number is decimal n ? n.ToString(CultureInfo.InvariantCulture) : Text(options, "number");
        o.Tax = (decimal?)NumberOf(options, "tax", 0, 100);
        o.Payment = Texts(options, "payment");
        o.Data = options.GetValueOrDefault("data");
        o.MathPictures = Choice(options, "maths", ["native", "pictures"]) == "pictures";
        o.ChartPictures = Choice(options, "charts", ["native", "pictures"]) == "pictures";
        o.Interactive = Flag(options, "interactive") ?? false;
        o.PdfStandard = Choice(options, "pdf_standard", PdfStandards);
        o.Typst = Text(options, "typst");
        o.Fonts = FontFolders(Texts(options, "fonts"), folder);
        return o;
    }

    /// <summary>
    /// A template is one of the built-in layouts or the project's own: <c>template: "house"</c> is
    /// templates/house.typ for PDF, templates/house.docx for Word's styles and templates/house.css for web pages,
    /// whichever of them exist; a file can be named too. Formats without a file of their own use the article layout.
    /// </summary>
    private void ReadTemplate(IReadOnlyDictionary<string, object?> options, string folder)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? name = Text(options, "template");
        if (name is not null && Templates.Contains(name))
        {
            Template = name;
        }
        else if (name is not null)
        {
            string extension = Path.GetExtension(name).ToLowerInvariant();
            foreach (string kind in TemplateKinds)
            {
                string file = extension == kind ? name : extension.Length == 0 ? $"templates/{name}{kind}" : "";
                if (file.Length > 0 && FindFile(file, folder) is var full && File.Exists(full))
                {
                    files[kind] = full;
                }
            }

            if (files.Count == 0)
            {
                string? near = Near(name, Templates);
                throw new SinewPluginException($"template: \"{name}\" is not one of {string.Join(", ", Templates.Select(c => $"\"{c}\""))}"
                    + (near is not null ? $"; did you mean \"{near}\"?" : $", and there is no {(extension.Length == 0 ? $"templates/{name}.typ, .docx or .css" : name)}"));
            }
        }

        if (Text(options, "reference") is { } reference)
        {
            string full = FindFile(reference, folder);
            if (!File.Exists(full) || !full.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
            {
                throw new SinewPluginException(File.Exists(full) ? "reference: must be a Word .docx file" : $"reference: there is no file {reference}");
            }

            files[".docx"] = full;
        }

        TemplateFiles = files;
    }

    private static readonly string[] TemplateKinds = [".typ", ".docx", ".css"];

    private static List<string> BibliographyFiles(IEnumerable<string> names, string folder)
    {
        var files = new List<string>();
        foreach (string name in names)
        {
            string full = FindFile(name, folder);
            if (!File.Exists(full))
            {
                throw new SinewPluginException($"bibliography: there is no file {name}");
            }

            if (Path.GetExtension(full).ToLowerInvariant() is not (".bib" or ".yml" or ".yaml"))
            {
                throw new SinewPluginException($"bibliography: {name} must be a BibTeX file (.bib) or a Hayagriva file (.yml or .yaml)");
            }

            if (!files.Contains(full))
            {
                files.Add(full);
            }
        }

        return files;
    }

    private static string CitationStyle(string style, string folder)
    {
        if (style.EndsWith(".csl", StringComparison.OrdinalIgnoreCase))
        {
            string full = FindFile(style, folder);
            return File.Exists(full) ? full : throw new SinewPluginException($"style: there is no file {style}");
        }

        if (CitationStyles.All.Contains(style))
        {
            return style;
        }

        string? near = Near(style, CitationStyles.All);
        throw new SinewPluginException($"style: there is no citation style \"{style}\""
            + (near is null ? "; use a style's name such as \"ieee\", \"apa\" or \"vancouver\", or a .csl file" : $"; did you mean \"{near}\"?"));
    }

    /// <summary>The folders in <c>fonts:</c>, or else the project's fonts folder when it has one.</summary>
    private static List<string> FontFolders(List<string> names, string outputFolder)
    {
        var folders = new List<string>();
        foreach (string name in names)
        {
            string full = FindFile(name, outputFolder, Directory.Exists);
            folders.Add(Directory.Exists(full) ? full : throw new SinewPluginException($"fonts: there is no folder {name}"));
        }

        if (names.Count == 0 && FindFile("fonts", outputFolder, Directory.Exists) is var usual && Directory.Exists(usual) && FontFile.In(usual).Any())
        {
            folders.Add(usual);
        }

        return folders;
    }

    /// <summary>A date option as it is printed, and as a date when it was one.</summary>
    private static (string? Text, DateOnly? Day) DateOf(IReadOnlyDictionary<string, object?> options, string name, string lang)
    {
        DateOnly? day = options.GetValueOrDefault(name) switch
        {
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            true => DateOnly.FromDateTime(DateTime.Today),
            _ => null,
        };
        return options.GetValueOrDefault(name) switch
        {
            null or false => (null, null),
            string s => (s, null),
            _ when day is { } d => (Words.For(lang).Written(d), d),
            _ => throw new SinewPluginException($"{name}: must be a date, a text or true for today"),
        };
    }

    /// <summary>
    /// A file named relative to the folder sinew runs in, as for read, or else to the saved file's folder or a
    /// folder above it (scripts often save into out/ next to their data).
    /// </summary>
    public static string FindFile(string name, string outputFolder, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        string first = Path.GetFullPath(name);
        if (exists(first) || Path.IsPathRooted(name))
        {
            return first;
        }

        for (var dir = new DirectoryInfo(outputFolder); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, name);
            if (exists(candidate))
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

    private static double? NumberOf(IReadOnlyDictionary<string, object?> options, string name, double min, double max)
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
