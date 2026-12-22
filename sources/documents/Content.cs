using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>Turns whatever is saved into a document, and numbers its sections, figures, tables and equations.</summary>
public static class Content
{
    /// <summary>The kind of the values the document functions return.</summary>
    public const string PartKind = "document_part";

    /// <summary>Rows a table keeps at most.</summary>
    public const int MaxRows = 2000;

    /// <summary>
    /// Any value as a document: a report as it is, a table, a picture, another plugin's value as it presents
    /// itself for documents, a text as a paragraph.
    /// </summary>
    public static SinewDocument ToDocument(object? value) => value switch
    {
        SinewDocument document => document,
        _ => new SinewDocument("", Blocks(value)),
    };

    /// <summary>Any value as document blocks.</summary>
    public static IReadOnlyList<DocBlock> Blocks(object? value) => value switch
    {
        null => [],
        SinewDocument document => document.Blocks,
        DocBlock block => [block],
        IEnumerable<DocBlock> blocks => [.. blocks],
        SinewObject { Kind: PartKind, Data: SinewDocument part } => part.Blocks,
        SinewObject { Document: { } document } => document,
        SinewObject other => throw new SinewPluginException($"a {other.Kind.Replace('_', ' ')} from the {other.Plugin ?? "other"} plugin cannot go into a document; update that plugin"),
        SinewTable table => [Table(table)],
        SinewPicture picture => [new DocImage(picture)],
        string text => Markup.Markdown(text),
        IEnumerable<object?> list => [.. list.SelectMany(Blocks)],
        _ => [new DocParagraph(Cell(value))],
    };

    /// <summary>A table with each cell written as Sinew writes it, numbers to the right.</summary>
    public static DocTable Table(SinewTable table)
    {
        var columns = table.Columns.Select(c => new DocColumn(
            c.Name, c.Name, c.Type, c.Unit, c.Places, c.Type is "number" or "float" ? "right" : "left")).ToList();
        var rows = table.Rows.Take(MaxRows).Select(row => new DocRow(
            [.. row.Select((cell, i) => new DocCell(cell is SinewQuantity q ? q.Value : cell, WithUnit(cell, table.Columns[i])))])).ToList();
        IReadOnlyList<string>? notes = table.Rows.Count > MaxRows ? [$"First {MaxRows} of {table.Rows.Count} rows."] : null;
        return new DocTable(columns, rows, Notes: notes);
    }

    /// <summary>A cell as Sinew shows it: a number of a column with a unit has the unit after it.</summary>
    private static string WithUnit(object? value, SinewColumn column)
        => value is decimal && column.Unit is { } unit ? Cell(value, column.Places) + " " + unit : Cell(value, column.Places);

    /// <summary>A value as text in a table cell.</summary>
    public static string Cell(object? value, int? places = null) => value switch
    {
        null => "",
        decimal d when places is int p => d.ToString("F" + p.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        double f => f.ToString("G6", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        SinewQuantity q => $"{Cell(q.Value, places)} {q.Unit}",
        string s => s,
        _ => value.ToString() ?? "",
    };

    /// <summary>The sources a report was read from, as Sinew lists them, or none.</summary>
    public static IReadOnlyList<string> Sources(SinewDocument document)
        => document.Meta is { } meta && meta.TryGetValue("sources", out object? sources) && sources is IEnumerable<object?> list
            ? [.. list.OfType<string>()]
            : [];

    /// <summary>The text of the blocks, for alt text and the terminal.</summary>
    public static string PlainText(IEnumerable<DocBlock> blocks) => string.Join("\n", blocks.Select(b => b switch
    {
        DocParagraph p => Markup.Text(p.Inlines),
        DocSection s => s.Title + "\n" + PlainText(s.Blocks),
        DocMath m => m.Math,
        DocCode c => c.Code,
        DocContents => "[contents]",
        DocPageBreak => "[page break]",
        DocFigure f => (f.Caption is null ? "" : Markup.Text(f.Caption) + "\n") + PlainText([f.Body]),
        DocImage i => $"[picture{(i.Picture.Alt is null ? "" : ": " + i.Picture.Alt)}]",
        DocTable t => $"[table{(t.Title is null ? "" : ": " + t.Title)}]",
        DocRaw r => $"[{r.Format}]",
        _ => "",
    }));
}

/// <summary>
/// What cross-references point to: each labelled section, figure, table and equation with its number, for the
/// writers that number things themselves (HTML and Word; Typst numbers on its own).
/// </summary>
public sealed class Numbers
{
    private readonly Dictionary<DocBlock, string> numbered = new(ReferenceEqualityComparer.Instance);

    /// <summary>Label → how a reference to it reads, such as "Figure 2", and the anchor it links to.</summary>
    public Dictionary<string, (string Text, string Anchor)> Labels { get; } = new(StringComparer.Ordinal);

    public Numbers(IEnumerable<DocBlock> blocks, bool numberSections, Words words)
    {
        int figures = 0, tables = 0, equations = 0;
        var section = new List<int>();

        void Walk(IEnumerable<DocBlock> items, int depth)
        {
            foreach (var block in items)
            {
                switch (block)
                {
                    case DocSection s:
                        while (section.Count > depth + 1)
                        {
                            section.RemoveAt(section.Count - 1);
                        }

                        if (section.Count == depth)
                        {
                            section.Add(0);
                        }

                        section[depth]++;
                        string number = string.Join('.', section.Take(depth + 1));
                        numbered[s] = number;
                        if (s.Label is { } sl)
                        {
                            Labels[sl] = ((numberSections ? words.Section + " " + number : "“" + s.Title + "”"), Anchor(sl));
                        }

                        Walk(s.Blocks, depth + 1);
                        section.RemoveRange(depth + 1, section.Count - depth - 1);
                        break;
                    case DocFigure f:
                        bool isTable = f.Body is DocTable;
                        string n = (isTable ? ++tables : ++figures).ToString(CultureInfo.InvariantCulture);
                        numbered[f] = n;
                        if (f.Label is { } fl)
                        {
                            Labels[fl] = ((isTable ? words.Table : words.Figure) + " " + n, Anchor(fl));
                        }

                        break;
                    case DocTable t when t.Label is not null || t.Title is not null:
                        string tn = (++tables).ToString(CultureInfo.InvariantCulture);
                        numbered[t] = tn;
                        if (t.Label is { } tl)
                        {
                            Labels[tl] = (words.Table + " " + tn, Anchor(tl));
                        }

                        break;
                    case DocMath m when m.Label is not null:
                        string en = (++equations).ToString(CultureInfo.InvariantCulture);
                        numbered[m] = en;
                        Labels[m.Label] = (words.Equation + " " + en, Anchor(m.Label));
                        break;
                    case DocList l:
                        foreach (var item in l.Items)
                        {
                            Walk(item, depth);
                        }

                        break;
                    case DocQuote q:
                        Walk(q.Blocks, depth);
                        break;
                }
            }
        }

        Walk(blocks, 0);
    }

    /// <summary>The number of a section, figure, table or equation, or null.</summary>
    public string? Of(DocBlock block) => numbered.TryGetValue(block, out string? n) ? n : null;

    /// <summary>A reference's text, or the label in question marks when nothing has it, as LaTeX does.</summary>
    public string RefText(string label) => Labels.TryGetValue(label, out var target) ? target.Text : "??" + label + "??";

    public static string Anchor(string label) => "ref-" + new string([.. label.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-')]);
}

/// <summary>The words a document writes itself, in the languages Sinew documents know; English for any other.</summary>
public sealed record Words(string Figure, string Table, string Section, string Equation, string Contents, string References, string Sources, string Abstract, string To, string From, string Date, string Subject, string Memo)
{
    public static Words For(string lang) => lang switch
    {
        "pl" => new("Rysunek", "Tabela", "Rozdział", "Równanie", "Spis treści", "Bibliografia", "Źródła", "Streszczenie", "Do", "Od", "Data", "Temat", "Notatka służbowa"),
        "de" => new("Abbildung", "Tabelle", "Abschnitt", "Gleichung", "Inhaltsverzeichnis", "Literatur", "Quellen", "Zusammenfassung", "An", "Von", "Datum", "Betreff", "Memo"),
        "fr" => new("Figure", "Tableau", "Section", "Équation", "Table des matières", "Bibliographie", "Sources", "Résumé", "À", "De", "Date", "Objet", "Note"),
        "es" => new("Figura", "Tabla", "Sección", "Ecuación", "Índice", "Bibliografía", "Fuentes", "Resumen", "Para", "De", "Fecha", "Asunto", "Memorando"),
        _ => new("Figure", "Table", "Section", "Equation", "Contents", "References", "Sources", "Abstract", "To", "From", "Date", "Subject", "Memorandum"),
    };
}
