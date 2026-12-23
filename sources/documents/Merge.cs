using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Mail merge: one document for each row of a table, or for each group of rows. The template is a built-in layout
/// (<c>"invoice"</c>), or a file of the project: Markdown or text with <c>{field}</c> where the row's values go, a
/// Word .docx with the same, or a Typst file that reads the row as JSON.
/// </summary>
public sealed partial class Merge
{
    /// <summary>A document to write: the rows it is about, and the file it goes to.</summary>
    private sealed record Job(string Path, IReadOnlyList<IReadOnlyList<object?>> Rows);

    private readonly SinewTable table;
    private readonly string? by;
    private readonly string lang;

    private Merge(SinewTable table, string? by, string lang)
    {
        this.table = table;
        this.by = by;
        this.lang = lang;
    }

    /// <summary>Writes the documents and returns a table of the files, in the order of the rows.</summary>
    /// <param name="template">A built-in layout, a file or the text itself.</param>
    /// <param name="rows">A table, or a list of records.</param>
    /// <param name="name">The files' names, with <c>{field}</c> for what differs.</param>
    /// <param name="by">A column whose equal values belong in one document.</param>
    /// <param name="options">The options <c>save</c> takes; their texts can have <c>{field}</c> too.</param>
    /// <param name="write">Writes a value as the kind of document a path names.</param>
    public static SinewTable Run(string template, object? rows, string name, string? by, IReadOnlyDictionary<string, object?> options, Action<object?, string, IReadOnlyDictionary<string, object?>> write)
    {
        var merge = new Merge(ToTable(rows), by, options.GetValueOrDefault("lang") as string ?? "en");
        if (by is not null && merge.Column(by) < 0)
        {
            throw merge.Unknown(by, "by");
        }

        var jobs = merge.Jobs(name);
        string extension = Path.GetExtension(name).ToLowerInvariant();
        string kind = template.Contains('\n') || template.Contains('{') ? "" : Path.GetExtension(template).ToLowerInvariant();
        string file = kind.Length == 0 ? "" : Options.FindFile(template, Path.GetDirectoryName(Path.GetFullPath(jobs.Count > 0 ? jobs[0].Path : name)) ?? ".");
        if (kind.Length > 0 && !File.Exists(file))
        {
            throw new SinewPluginException($"template: there is no file {template}");
        }

        Action<Job> make = kind switch
        {
            ".typ" when extension == ".pdf" => job => Typst.Template(file, merge.Json(job, options), job.Path, options.GetValueOrDefault("typst") as string),
            ".typ" => throw new SinewPluginException($"a Typst template makes PDF files, so name must end in .pdf, not \"{extension}\""),
            ".docx" when extension == ".docx" => merge.Word(File.ReadAllBytes(file)),
            ".docx" => throw new SinewPluginException($"a Word template makes Word files, so name must end in .docx, not \"{extension}\""),
            ".md" or ".markdown" or ".txt" => merge.Text(File.ReadAllText(file), options, write),
            "" when Options.Templates.Contains(template) => job => write(merge.Part(job), job.Path, merge.Filled(job, options, template)),
            "" when template.Contains('\n') || template.Contains('{') => merge.Text(template, options, write),
            "" => throw new SinewPluginException($"template: \"{template}\" is not one of {string.Join(", ", Options.Templates.Select(t => $"\"{t}\""))}, nor a .md, .txt, .docx or .typ file"
                + (Options.Near(template, Options.Templates) is { } near ? $"; did you mean \"{near}\"?" : "")),
            _ => throw new SinewPluginException($"template: must be a .md, .txt, .docx or .typ file, not {kind}"),
        };
        foreach (string folder in jobs.Select(j => Path.GetDirectoryName(j.Path) ?? "").Where(f => f.Length > 0).Distinct())
        {
            Directory.CreateDirectory(folder);
        }

        // the first alone, so that a mistake in the template is told once and before anything else is written
        if (jobs.Count > 0)
        {
            make(jobs[0]);
        }

        try
        {
            Parallel.ForEach(jobs.Skip(1), new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 8) }, make);
        }
        catch (AggregateException ex)
        {
            throw ex.InnerExceptions.OfType<SinewPluginException>().FirstOrDefault() ?? ex.InnerExceptions[0];
        }

        return new SinewTable([new SinewColumn("file", "text"), new SinewColumn("rows", "number")], [.. jobs.Select(j => (IReadOnlyList<object?>)[j.Path, (decimal)j.Rows.Count])]);
    }

    private static SinewTable ToTable(object? value)
    {
        switch (value)
        {
            case SinewTable table:
                return table;
            case IReadOnlyDictionary<string, object?> one:
                return ToTable(new List<object?> { one });
            case IEnumerable<object?> list when list.All(i => i is IReadOnlyDictionary<string, object?>):
                var records = list.Cast<IReadOnlyDictionary<string, object?>>().ToList();
                var names = records.SelectMany(r => r.Keys).Distinct().ToList();
                return new SinewTable([.. names.Select(n => new SinewColumn(n, "text"))], [.. records.Select(r => (IReadOnlyList<object?>)[.. names.Select(n => r.GetValueOrDefault(n))])]);
            default:
                throw new SinewPluginException("rows: must be a table or a list of records");
        }
    }

    private int Column(string name) => table.Columns.ToList().FindIndex(c => c.Name == name);

    private SinewPluginException Unknown(string field, string where)
        => new($"{where}: the rows have no column '{field}'" + (Options.Near(field, table.Columns.Select(c => c.Name)) is { } near ? $"; did you mean '{near}'?" : $"; they have {string.Join(", ", table.Columns.Select(c => c.Name))}"));

    private List<Job> Jobs(string name)
    {
        int key = by is null ? -1 : Column(by);
        var groups = key < 0 ? table.Rows.Select(r => (IReadOnlyList<IReadOnlyList<object?>>)[r])
            : table.Rows.GroupBy(r => Content.Cell(r[key])).Select(g => (IReadOnlyList<IReadOnlyList<object?>>)[.. g]);
        var jobs = groups.Select(g => new Job(Fill(name, g[0], "name", FileName), g)).ToList();
        if (jobs.GroupBy(j => Path.GetFullPath(j.Path), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } same)
        {
            throw new SinewPluginException(name.Contains('{')
                ? $"name: {same.Count()} documents would all be {same.First().Path}; use a column that differs for each, or by: to put their rows in one"
                : "name: every document would have the same name; put a column in it, such as \"out/\\{id\\}.pdf\" (in a Sinew text the braces need a backslash)");
        }

        return jobs;
    }

    [GeneratedRegex(@"\{([\p{L}_][\p{L}\p{N}_]*)\}")]
    private static partial Regex Fields();

    /// <summary>The text with each <c>{field}</c> replaced by the row's value.</summary>
    private string Fill(string text, IReadOnlyList<object?> row, string where, Func<string, string>? safe = null) => Fields().Replace(text, m =>
    {
        int i = Column(m.Groups[1].Value);
        if (i < 0)
        {
            throw Unknown(m.Groups[1].Value, where);
        }

        string value = Shown(row[i], table.Columns[i], plain: safe == (Func<string, string>)FileName);
        return safe is null ? value : safe(value);
    });

    /// <summary>A value as a letter has it: dates written out, numbers with their column's places and unit.</summary>
    private string Shown(object? value, SinewColumn column, bool plain) => value switch
    {
        DateOnly d when !plain => Words.For(lang).Written(d),
        decimal d when !plain && column.Unit is { } unit => Content.Cell(d, column.Places) + "\u00A0" + unit,
        _ => Content.Cell(value, column.Places),
    };

    /// <summary>A value as a part of a file's name: without what file systems keep for themselves.</summary>
    private static string FileName(string value)
    {
        string name = string.Concat(value.Trim().Select(c => c < ' ' || "/\\:*?\"<>|".Contains(c) ? '-' : c)).TrimStart('.');
        return name.Length > 0 ? name : "none";
    }

    /// <summary>A value in Markdown, where it must read as it is.</summary>
    private static string Literal(string value) => string.Concat(value.Select(c => "\\`*_[]$@^#|".Contains(c) ? "\\" + c : c == '\n' ? " " : c.ToString()));

    private Dictionary<string, object?> Filled(Job job, IReadOnlyDictionary<string, object?> options, string? layout = null)
    {
        object? Value(object? value, string name) => value switch
        {
            string s => Fill(s, job.Rows[0], name),
            IReadOnlyDictionary<string, object?> record => record.ToDictionary(f => f.Key, f => Value(f.Value, name)),
            SinewTable => value,
            IEnumerable<object?> list => list.Select(i => Value(i, name)).ToList(),
            _ => value,
        };

        var filled = options.ToDictionary(p => p.Key, p => Value(p.Value, p.Key), StringComparer.Ordinal);
        if (layout is not null)
        {
            filled["template"] = layout;
        }

        return filled;
    }

    /// <summary>The rows of a document as a table, without the column they are grouped by.</summary>
    private SinewTable Part(Job job)
    {
        var keep = Enumerable.Range(0, table.Columns.Count).Where(i => table.Columns[i].Name != by).ToList();
        return new SinewTable([.. keep.Select(i => table.Columns[i])], [.. job.Rows.Select(r => (IReadOnlyList<object?>)[.. keep.Select(i => r[i])])]);
    }

    // ----- Markdown -----

    private Action<Job> Text(string text, IReadOnlyDictionary<string, object?> options, Action<object?, string, IReadOnlyDictionary<string, object?>> write) => job =>
    {
        // {rows} on a line of its own is the table of the document's rows
        var blocks = new List<DocBlock>();
        var part = new StringBuilder();
        void Close()
        {
            blocks.AddRange(Markup.Markdown(Fill(part.ToString(), job.Rows[0], "template", Literal)));
            part.Clear();
        }

        foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.Trim() == "{rows}" && Column("rows") < 0)
            {
                Close();
                blocks.Add(Content.Table(Part(job)));
            }
            else
            {
                part.Append(line).Append('\n');
            }
        }

        Close();
        write(new SinewDocument("", blocks), job.Path, Filled(job, options));
    };

    // ----- Typst -----

    /// <summary>The first row's values by name, all the rows, and the options.</summary>
    private byte[] Json(Job job, IReadOnlyDictionary<string, object?> options)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            void Record(IEnumerable<(string Name, object? Value)> fields)
            {
                foreach (var (name, value) in fields)
                {
                    json.WritePropertyName(name);
                    Value(value);
                }
            }

            void Value(object? value)
            {
                switch (value)
                {
                    case null:
                        json.WriteNullValue();
                        break;
                    case bool b:
                        json.WriteBooleanValue(b);
                        break;
                    case decimal d:
                        json.WriteNumberValue(d);
                        break;
                    case double f when double.IsFinite(f):
                        json.WriteNumberValue(f);
                        break;
                    case SinewQuantity q:
                        json.WriteNumberValue(q.Value);
                        break;
                    case SinewTable t:
                        Value(t.Rows.Select(r => (object?)t.Columns.Select((c, i) => (c.Name, r[i])).ToDictionary(f => f.Name, f => f.Item2)).ToList());
                        break;
                    case IReadOnlyDictionary<string, object?> record:
                        json.WriteStartObject();
                        Record(record.Select(f => (f.Key, f.Value)));
                        json.WriteEndObject();
                        break;
                    case IEnumerable<object?> list:
                        json.WriteStartArray();
                        list.ToList().ForEach(Value);
                        json.WriteEndArray();
                        break;
                    default:
                        json.WriteStringValue(Content.Cell(value));
                        break;
                }
            }

            json.WriteStartObject();
            Record(table.Columns.Select((c, i) => (c.Name, job.Rows[0][i])));
            if (Column("rows") < 0)
            {
                json.WritePropertyName("rows");
                Value(new SinewTable(table.Columns, job.Rows));
            }

            if (Column("options") < 0)
            {
                json.WritePropertyName("options");
                Value(Filled(job, options));
            }

            json.WriteEndObject();
        }

        return stream.ToArray();
    }

    // ----- Word -----

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>
    /// Fills the fields of a Word file, also in its headers, footers and notes. A table row with fields is repeated
    /// for each row of the document's group.
    /// </summary>
    private Action<Job> Word(byte[] template) => job =>
    {
        using var stream = new MemoryStream();
        try
        {
            using var from = new ZipArchive(new MemoryStream(template), ZipArchiveMode.Read);
            using var to = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            foreach (var entry in from.Entries)
            {
                using var read = entry.Open();
                using var copy = new MemoryStream();
                read.CopyTo(copy);
                byte[] data = copy.ToArray();
                if (entry.FullName.StartsWith("word/", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal) && !entry.FullName.Contains("/_rels/", StringComparison.Ordinal))
                {
                    var part = XDocument.Load(new MemoryStream(data), LoadOptions.PreserveWhitespace);
                    if (part.Descendants(W + "t").Any(t => t.Value.Contains('{') || t.Value.Contains('}')))
                    {
                        Fill(part.Root!, job);
                        using var changed = new MemoryStream();
                        part.Save(changed, SaveOptions.DisableFormatting);
                        data = changed.ToArray();
                    }
                }

                Zip.Add(to, entry.FullName, data);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
        {
            throw new SinewPluginException($"template: this is not a Word .docx file ({ex.Message})");
        }

        File.WriteAllBytes(job.Path, stream.ToArray());
    };

    private void Fill(XElement part, Job job)
    {
        static string TextOf(XElement e) => string.Concat(e.Descendants(W + "t").Select(t => t.Value));
        if (by is not null)
        {
            foreach (var row in part.Descendants(W + "tr").Where(r => !r.Descendants(W + "tr").Any() && Fields().IsMatch(TextOf(r))).ToList())
            {
                var copies = job.Rows.Select(values =>
                {
                    var copy = new XElement(row);
                    Paragraphs(copy, values);
                    return copy;
                }).ToList();
                row.ReplaceWith(copies);
            }
        }

        Paragraphs(part, job.Rows[0]);
    }

    private void Paragraphs(XElement part, IReadOnlyList<object?> values)
    {
        foreach (var paragraph in part.DescendantsAndSelf(W + "p").ToList())
        {
            // Word often splits a text into runs in the middle of a word, so a field is looked for in the whole
            // paragraph, and its value goes where it starts
            var texts = paragraph.Descendants(W + "t").Where(t => t.Ancestors(W + "p").First() == paragraph).ToList();
            string whole = string.Concat(texts.Select(t => t.Value));
            foreach (Match field in Fields().Matches(whole).Reverse())
            {
                string value = Fill(field.Value, values, "template");
                int at = 0;
                bool placed = false;
                foreach (var text in texts)
                {
                    int length = text.Value.Length, from = Math.Max(field.Index - at, 0), to = Math.Min(field.Index + field.Length - at, length);
                    if (from < to)
                    {
                        text.Value = text.Value[..from] + (placed ? "" : value) + text.Value[to..];
                        text.SetAttributeValue(XNamespace.Xml + "space", "preserve");
                        placed = true;
                    }

                    at += length;
                }
            }

            // a value of several lines
            foreach (var text in texts.Where(t => t.Value.Contains('\n')).ToList())
            {
                var lines = text.Value.Split('\n');
                text.ReplaceWith(lines.SelectMany((l, i) => i == 0 ? new object[] { Piece(l) } : [new XElement(W + "br"), Piece(l)]).ToArray());
            }
        }

        static XElement Piece(string text) => new(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), string.Concat(text.Where(c => c >= ' ' || c == '\t')));
    }
}
