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
        SinewChart chart => [new DocImage(chart.Picture) { Chart = chart }],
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
        DocRaw r when OwnParts.IsOwn(r) => PlainText([OwnParts.Read(r)]),
        DocRaw r => $"[{r.Format}]",
        DocListOf l => $"[list of {l.Kind}]",
        DocAppendix => "[appendices]",
        DocReferences => "[references]",
        _ => "",
    }));
}
