using System.Globalization;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document as Typst markup, which the bundled Typst turns into PDF. Pictures are written as files
/// next to the markup, and so are the bibliography, a citation style of the project's own and Sinew's colours for code.
/// </summary>
public sealed class TypstWriter
{
    private readonly Prepared doc;
    private readonly Options o;
    private readonly Words words;
    private readonly StringBuilder sb = new();
    private readonly Func<int, string> imageName;
    private readonly string? template;
    private bool referencesPlaced;

    private TypstWriter(Prepared doc, Func<int, string> imageName, string? template)
    {
        this.doc = doc;
        o = doc.Options;
        words = doc.Words;
        this.imageName = imageName;
        this.template = template;
    }

    /// <summary>The files the markup refers to, by the name it uses.</summary>
    public List<(string Name, byte[] Data)> Files { get; } = [];

    private int images;

    /// <summary>The markup, and the files to write next to it.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="imageName">The name of the nth picture without its extension; image-1, image-2… when not given.</param>
    /// <param name="template">How the markup names the project's own Typst template, when it has one.</param>
    public static (string Markup, List<(string Name, byte[] Data)> Files) Write(Prepared doc, Func<int, string>? imageName = null, string? template = null)
    {
        var writer = new TypstWriter(doc, imageName ?? (n => $"image-{n}"), template);
        writer.Document();
        return (writer.sb.ToString(), writer.Files);
    }

    /// <summary>The files besides pictures that documents share: the bibliography, a .csl style and Sinew's syntax.</summary>
    public static List<(string Name, byte[] Data)> SharedFiles(Options o) =>
    [
        .. o.Bibliography.Select((file, i) => (BibliographyName(o, i), File.ReadAllBytes(file))),
        .. o.Style.EndsWith(".csl", StringComparison.OrdinalIgnoreCase) ? new[] { (Path.GetFileName(o.Style), File.ReadAllBytes(o.Style)) } : [],
        (SinewSyntax.FileName, Encoding.UTF8.GetBytes(SinewSyntax.Text)),
    ];

    /// <summary>A bibliography file keeps its name, unless an earlier one from another folder has it.</summary>
    public static string BibliographyName(Options o, int index)
    {
        string name = Path.GetFileName(o.Bibliography[index]);
        return o.Bibliography.Take(index).Any(b => string.Equals(Path.GetFileName(b), name, StringComparison.OrdinalIgnoreCase)) ? $"{index + 1}-{name}" : name;
    }

    /// <summary>The call that sets the reference list, with <paramref name="title"/> as Typst code.</summary>
    public static string BibliographyCall(Options o, string title)
        => $"#bibliography(({string.Concat(o.Bibliography.Select((_, i) => Str(BibliographyName(o, i)) + ","))}), title: {title}, style: "
            + Str(o.Style.EndsWith(".csl", StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(o.Style) : CitationStyles.TypstName(o.Style)) + ")";

    private double TextWidthPt
    {
        get
        {
            var (w, _) = o.PaperSize();
            return ((w - 2 * o.Margin) * 72 / 25.4 - (o.Columns - 1) * Units.ColumnGap / 20.0) / o.Columns;
        }
    }

    private void Document()
    {
        Preamble();
        if (template is null)
        {
            switch (o.Template)
            {
                case "letter":
                    Letter();
                    break;
                case "memo":
                    Memo();
                    break;
                case "invoice":
                    break; // its top is a part of the document
                default:
                    TitleBlock();
                    break;
            }
        }

        if (o.Toc)
        {
            Block(new DocContents(), 1);
        }

        foreach (string kind in o.Lists)
        {
            Block(new DocListOf(kind), 1);
        }

        if ((o.Toc || o.Lists.Count > 0) && o.TitlePage)
        {
            Line("#pagebreak(weak: true)");
        }

        Blocks(doc.Blocks, 1);
        if (!referencesPlaced)
        {
            References();
        }

        if (template is null && o.Template is "letter" && o.Signature is { } signature)
        {
            Line();
            Line("#v(2em)");
            Line(Escape(signature).Replace("\n", " \\\n", StringComparison.Ordinal));
        }

        if (doc.Sources.Count > 0)
        {
            Line();
            Line("#v(1.5em)");
            Line($"#block(text(size: 0.8em)[*{Escape(words.Sources)}* \\");
            foreach (string source in doc.Sources)
            {
                Line(Escape(source) + " \\");
            }

            Line("])");
        }
    }

    private void References()
    {
        referencesPlaced = true;
        if (doc.Cites)
        {
            Line();
            Line(BibliographyCall(o, Str(words.References)));
        }
    }

    private void Preamble()
    {
        var (w, h) = o.PaperSize();
        Line("// Written by the Sinew documents plugin.");
        var meta = new List<string>();
        if (o.Title is { } title)
        {
            meta.Add("title: " + Str(title));
        }

        if (o.Authors.Count > 0)
        {
            meta.Add($"author: ({string.Join(", ", o.Authors.Select(Str))},)");
        }

        // PDF/A files must say when they were made; the others leave it out, so the same document gives the same file
        var day = o.Day ?? (o.PdfStandard is null ? null : DateOnly.FromDateTime(DateTime.Today));
        meta.Add(o.PdfStandard is not null && day is { } d ? $"date: datetime(year: {d.Year}, month: {d.Month}, day: {d.Day})" : "date: none");
        Line($"#set document({string.Join(", ", meta)})");

        string footer = (o.Footer, o.PageNumbers) switch
        {
            (null, true) => "context align(center, text(size: 0.85em, counter(page).display(\"1\")))",
            (null, false) => "none",
            ({ } f, true) => $"context grid(columns: (1fr, auto), text(size: 0.85em)[{Escape(f)}], text(size: 0.85em, counter(page).display(\"1\")))",
            ({ } f, false) => $"align(center, text(size: 0.85em)[{Escape(f)}])",
        };
        string header = o.Header is { } hd ? $"align(right, text(size: 0.85em)[{Escape(hd)}])" : "none";
        // the first page of a document with a title page or a letterhead has no header
        if (o.Header is not null && (o.TitlePage || o.Template is "letter"))
        {
            header = $"context if counter(page).get().first() > 1 {{ {header} }}";
        }

        Line($"#set page(width: {Mm(w)}, height: {Mm(h)}, margin: {Mm(o.Margin)}, columns: {o.Columns}, header: {header}, footer: {footer})");
        string font = o.Font is { } f2 ? $"({Str(f2)}, \"New Computer Modern\")" : "\"New Computer Modern\"";
        Line($"#set text(font: {font}, size: {Num(o.Size)}pt, lang: {Str(o.Lang)})");
        Line("#set par(justify: true)");
        Line("#show table: set par(justify: false)");
        Line("#show grid: set par(justify: false)");
        Line("#show heading: set par(justify: false)");
        Line(o.Numbering ? "#set heading(numbering: \"1.1\")" : "#set heading(numbering: none)");
        Line("#set math.equation(numbering: \"(1)\")");
        Line("#show raw.where(block: true): set block(fill: luma(246), inset: 8pt, radius: 2pt, width: 100%)");
        Line("#show raw: set text(font: \"DejaVu Sans Mono\", size: 0.9em)");
        Line("#show link: set text(fill: rgb(\"#1f4e9a\"))");
        Line($"#set heading(supplement: [{Escape(words.Section)}])");
        Line($"#set math.equation(supplement: [{Escape(words.Equation)}])");
        if (Tree.All(doc.Blocks).OfType<DocFigure>().Any(f => f.Caption is not null && Tree.Inlines(f.Caption).Any(i => i is DocFootnote)))
        {
            // the lists of figures repeat captions, but not their footnotes
            Line("#let in-outline = state(\"in-outline\", false)");
            Line("#show outline: it => { in-outline.update(true); it; in-outline.update(false) }");
        }

        Line("#show figure.where(kind: table): set figure.caption(position: top)");
        Line("#show figure.where(kind: table): set block(breakable: true)");
        if (Tree.All(doc.Blocks).OfType<DocCode>().Any(c => c.Language is "sinew" or "snw"))
        {
            Line($"#set raw(syntaxes: {Str(SinewSyntax.FileName)})");
            Files.Add((SinewSyntax.FileName, Encoding.UTF8.GetBytes(SinewSyntax.Text)));
        }

        if (doc.Cites)
        {
            Files.AddRange(SharedFiles(o).Where(f => f.Name != SinewSyntax.FileName));
        }

        if (o.Template == "report")
        {
            Line("#show heading.where(level: 1): it => { pagebreak(weak: true); v(2em); text(size: 1.6em, it); v(1em) }");
        }

        if (template is not null)
        {
            // the project's template gets what the options say, and sets the title and everything around the text
            Line($"#import {Str(template)}: template");
            Line("#show: body => template((");
            foreach (var (name, value) in Info())
            {
                Line($"  {name}: {value},");
            }

            if (o.Abstract is not null)
            {
                sb.Append("  abstract: [");
                Inlines(doc.Abstract);
                Line("],");
            }

            Line("), body)");
        }

        Line();
    }

    /// <summary>What a project template is given, as Typst values.</summary>
    private IEnumerable<(string Name, string Value)> Info() =>
    [
        ("title", Value(o.Title)), ("subtitle", Value(o.Subtitle)), ("authors", Value(o.Authors)), ("date", Value(o.Date)),
        ("to", Value(o.To)), ("from", Value(o.From)), ("subject", Value(o.Subject)), ("signature", Value(o.Signature)),
        ("number", Value(o.Number)), ("due", Value(o.Due)), ("lang", Value(o.Lang)), ("data", Value(o.Data)),
        .. o.Abstract is null ? new[] { ("abstract", "none") } : [],
    ];

    /// <summary>A Sinew value as Typst code: records are dictionaries, and tables arrays of them.</summary>
    public static string Value(object? value) => value switch
    {
        null => "none",
        string s => Str(s),
        bool b => b ? "true" : "false",
        decimal d => d < 0 ? $"({d.ToString(CultureInfo.InvariantCulture)})" : d.ToString(CultureInfo.InvariantCulture),
        double f => double.IsFinite(f) ? $"float({Str(f.ToString("R", CultureInfo.InvariantCulture))})" : "none",
        DateOnly d => $"datetime(year: {d.Year}, month: {d.Month}, day: {d.Day})",
        DateTime t => $"datetime(year: {t.Year}, month: {t.Month}, day: {t.Day}, hour: {t.Hour}, minute: {t.Minute}, second: {t.Second})",
        SinewTable t => "(" + string.Concat(t.Rows.Select(row => Dictionary(t.Columns.Select((c, i) => (c.Name, row[i]))) + ", ")) + ")",
        IReadOnlyDictionary<string, object?> record => Dictionary(record.Select(f => (f.Key, f.Value))),
        IEnumerable<object?> list => "(" + string.Concat(list.Select(i => Value(i) + ", ")) + ")",
        _ => Str(Content.Cell(value)),
    };

    private static string Dictionary(IEnumerable<(string Key, object? Value)> fields)
    {
        string inside = string.Join(", ", fields.Select(f => $"{Str(f.Key)}: {Value(f.Value)}"));
        return inside.Length == 0 ? "(:)" : $"({inside})";
    }

    private void TitleBlock()
    {
        if (o.Title is null && o.Authors.Count == 0)
        {
            return;
        }

        if (o.TitlePage)
        {
            Line("#page(columns: 1, header: none, footer: none)[");
            Line("#v(1fr)");
            Line("#align(center)[");
            TitleLines(2.2);
            Line("]");
            Line("#v(1.4fr)");
            Line("]");
            Line();
            if (o.Abstract is not null)
            {
                Abstract();
            }

            return;
        }

        Line(o.Columns > 1 ? "#place(top + center, float: true, scope: \"parent\", clearance: 2em)[" : "#align(center)[");
        TitleLines(1.7);
        if (o.Abstract is not null)
        {
            Abstract();
        }

        Line("]");
        Line();
    }

    private void TitleLines(double scale)
    {
        if (o.Title is { } title)
        {
            Line($"#text(size: {Num(scale)}em, weight: \"bold\")[{Escape(title)}]");
            Line();
        }

        if (o.Subtitle is { } subtitle)
        {
            Line($"#text(size: {Num(1 + (scale - 1) / 2)}em)[{Escape(subtitle)}]");
            Line();
        }

        if (o.Authors.Count > 0)
        {
            Line($"#v(0.6em) #text(size: 1.1em)[{string.Join(" #h(1.5em) ", o.Authors.Select(Escape))}]");
            Line();
        }

        if (o.Date is { } date)
        {
            Line($"#text(size: 1.05em)[{Escape(date)}]");
            Line();
        }
    }

    private void Abstract()
    {
        Line("#v(1em)");
        Line("#block(width: 85%)[#set align(left); #set text(size: 0.9em)");
        Line($"#align(center)[*{Escape(words.Abstract)}*] #v(0.2em)");
        Inlines(doc.Abstract);
        Line();
        Line("]");
    }

    private void Letter()
    {
        if (o.From.Count > 0)
        {
            Line("#align(right)[" + string.Join(" \\\n", o.From.Select(Escape)) + "]");
            Line();
        }

        Line("#v(1.5em)");
        if (o.To.Count > 0)
        {
            Line(string.Join(" \\\n", o.To.Select(Escape)));
            Line();
        }

        Line("#v(1em)");
        if (o.Date is { } date)
        {
            Line("#align(right)[" + Escape(date) + "]");
            Line();
        }

        if ((o.Subject ?? o.Title) is { } subject)
        {
            Line("*" + Escape(subject) + "*");
            Line();
        }
    }

    private void Memo()
    {
        Line($"#text(size: 1.8em, weight: \"bold\")[{Escape(o.Title ?? words.Memo)}]");
        Line("#v(0.5em)");
        var rows = doc.MemoRows().ToList();
        if (rows.Count > 0)
        {
            Line("#grid(columns: (auto, 1fr), column-gutter: 1.2em, row-gutter: 0.6em,");
            foreach (var (label, value) in rows)
            {
                Line($"  [*{Escape(label)}:*], [{Escape(value)}],");
            }

            Line(")");
        }

        Line("#line(length: 100%, stroke: 0.8pt)");
        Line();
    }

    // ----- blocks -----

    private void Blocks(IEnumerable<DocBlock> blocks, int level)
    {
        foreach (var block in blocks)
        {
            Block(block, level);
            Line();
        }
    }

    private void Block(DocBlock block, int level)
    {
        switch (block)
        {
            case DocParagraph p:
                Inlines(p.Inlines, lineStart: true);
                Line();
                break;
            case DocSection s:
                Line($"{new string('=', Math.Min(level, 6))} {Escape(s.Title)}{LabelText(s.Label)}");
                Line();
                Blocks(s.Blocks, level + 1);
                break;
            case DocList l:
                Line($"#{(l.Ordered ? "enum" : "list")}(");
                foreach (var item in l.Items)
                {
                    sb.Append("  [");
                    Blocks(item, level);
                    TrimEnd();
                    Line("],");
                }

                Line(")");
                break;
            case DocCode c:
                Line($"#raw(block: true, lang: {Str(c.Language)}, {Str(c.Code)})");
                break;
            case DocMath m:
                Line(m.Label is null
                    ? $"#math.equation(block: true, numbering: none, ${Space(m.Math)}$)"
                    : $"${Space(m.Math)}$ <{m.Label}>");
                break;
            case DocQuote q:
                Line("#quote(block: true)[");
                Blocks(q.Blocks, level);
                TrimEnd();
                Line("]");
                break;
            case DocImage i:
                Line("#align(center, " + Image(i.Picture) + ")");
                break;
            case DocFigure f:
                Figure(f.Body, f.Caption, f.Label);
                break;
            case DocTable t when t.Title is not null || t.Label is not null:
                Figure(t, t.Title is null ? null : [new DocText(t.Title)], t.Label);
                break;
            case DocTable t:
                Line("#align(center)[");
                Table(t);
                Line("]");
                break;
            case DocRaw { Format: "typst" } raw:
                Line(raw.Text);
                break;
            case DocRaw raw:
                Line($"#text(fill: luma(110), style: \"italic\")[{Escape(Prepared.OnlyIn(raw))}]");
                break;
            case DocSides sides:
                Sides(sides);
                break;
            case DocAppendix:
                Appendix(level - 1);
                break;
            case DocReferences:
                References();
                break;
            case DocListOf l:
                Line($"#outline(title: {Str(words.ListOf(l.Kind))}, target: figure.where(kind: {FigureKind(l.Kind)}))");
                break;
            case DocPageBreak:
                Line("#pagebreak(weak: true)");
                break;
            case DocContents:
                Line($"#outline(title: {Str(words.Contents)})");
                break;
        }
    }

    private static string FigureKind(string kind) => kind switch { DocListOf.Tables => "table", DocListOf.Listings => "raw", _ => "image" };

    /// <summary>The sections from here on, at this depth, are lettered.</summary>
    private void Appendix(int depth)
    {
        if (appendix)
        {
            return;
        }

        appendix = true;
        Line($"#counter(heading).update((..n) => n.pos().slice(0, calc.min({depth}, n.pos().len())) + if {depth} == 0 {{ (0,) }} else {{ () }})");
        if (o.Numbering)
        {
            Line($"#set heading(numbering: \"{string.Concat(Enumerable.Repeat("1.", depth))}A.1\")");
        }

        Line($"#show heading.where(level: {depth + 1}): set heading(supplement: [{Escape(words.Appendix)}])");
    }

    private bool appendix;
    private bool inCaption;

    private void Sides(DocSides sides)
    {
        static string Lines(IReadOnlyList<DocSideLine> lines) => string.Join(" \\\n    ", lines.Select(l => l.Kind switch
        {
            "title" => $"#text(size: 1.9em, weight: \"bold\")[{Escape(l.Text)}]",
            "label" => $"#text(size: 0.85em, fill: luma(100))[{Escape(l.Text)}]",
            _ => Escape(l.Text),
        }));

        Line("#grid(columns: (1.4fr, 1fr), column-gutter: 2em, row-gutter: 2em,");
        foreach (var (left, right) in sides.Rows)
        {
            Line($"  [{Lines(left)}],");
            Line($"  [{Lines(right)}],");
        }

        Line(")");
        Line("#v(1.5em)");
    }

    private void Figure(DocBlock body, IReadOnlyList<DocInline>? caption, string? label)
    {
        if (body is DocTable { Label: { } inner } && label is null)
        {
            label = inner;
        }

        sb.Append("#figure(");
        if (body is DocTable t)
        {
            Line();
            sb.Append("  ");
            Table(t, inFigure: true);
            TrimEnd();
            sb.Append(',');
        }
        else if (body is DocImage image)
        {
            sb.Append(Image(image.Picture)).Append(',');
        }
        else
        {
            sb.Append('[');
            Block(body, 1);
            TrimEnd();
            sb.Append("],");
        }

        if (caption is not null)
        {
            sb.Append(" caption: [");
            inCaption = true;
            Inlines(caption);
            inCaption = false;
            sb.Append("],");
        }

        string kind = body switch { DocTable => DocListOf.Tables, DocCode => DocListOf.Listings, _ => DocListOf.Figures };
        sb.Append($" kind: {FigureKind(kind)}, supplement: [{Escape(doc.Numbers.WordFor(kind))}]");
        Line(")" + LabelText(label));
        if (body is DocTable { Subtitle: not null } or DocTable { Notes: not null } or DocTable { Source: not null })
        {
            TableNotes((DocTable)body);
        }
    }

    private string Image(SinewPicture picture)
    {
        string extension = picture.Mime switch { SinewPicture.Svg => "svg", "image/jpeg" => "jpg", _ => "png" };
        string name = imageName(++images) + "." + extension;
        Files.Add((name, picture.Data));
        double widthPt = picture.Width * 0.75;
        string width = widthPt <= 0 || widthPt > TextWidthPt ? "100%" : Num(widthPt) + "pt";
        string alt = picture.Alt is { } a ? ", alt: " + Str(a) : "";
        return $"image({Str(name)}, width: {width}{alt})";
    }

    private void Table(DocTable t, bool inFigure = false)
    {
        int n = t.Columns.Count;
        string align = string.Join(", ", t.Columns.Select(c => c.Align switch { "right" => "right", "center" => "center", _ => "left" }));
        Line($"{(inFigure ? "" : "#")}table(columns: {(o.WideTables ? $"(1fr{string.Concat(Enumerable.Repeat(", auto", n - 1))}{(n == 1 ? "," : "")})" : n)}, align: ({align},), stroke: none, inset: (x: 5pt, y: 3.5pt),");
        Line("  table.hline(stroke: 1pt),");
        sb.Append("  table.header(");
        foreach (var level in (t.Spanners ?? []).Select(s => s.Level).Distinct().OrderDescending())
        {
            var spanners = t.Spanners!.Where(s => s.Level == level).OrderBy(s => s.First).ToList();
            int column = 0;
            foreach (var s in spanners)
            {
                for (; column < s.First; column++)
                {
                    sb.Append("[], ");
                }

                sb.Append($"table.cell(colspan: {s.Last - s.First + 1}, align: center)[{Escape(s.Label)}], ");
                column = s.Last + 1;
            }

            for (; column < n; column++)
            {
                sb.Append("[], ");
            }

            foreach (var s in spanners)
            {
                sb.Append($"table.hline(start: {s.First}, end: {s.Last + 1}, stroke: 0.5pt), ");
            }
        }

        sb.Append(string.Join(", ", t.Columns.Select(c => $"[*{Escape(c.Label)}*]")));
        Line("),");
        Line("  table.hline(stroke: 0.6pt),");
        foreach (var row in t.Rows)
        {
            if (row.Kind is "total" or "subtotal")
            {
                Line($"  table.hline(stroke: {(row.Kind == "total" ? "0.6pt" : "0.3pt")}),");
            }

            sb.Append("  ");
            foreach (var cell in row.Cells)
            {
                sb.Append(Cell(cell, row.Kind)).Append(", ");
            }

            TrimEnd();
            Line();
        }

        sb.Append("  table.hline(stroke: 1pt),");
        Line();
        sb.Append(')');
        if (!inFigure)
        {
            Line();
            TableNotes(t);
        }
    }

    private void TableNotes(DocTable t)
    {
        var lines = new List<string>();
        if (t.Subtitle is { } sub)
        {
            lines.Add(Escape(sub));
        }

        lines.AddRange((t.Notes ?? []).Select(Escape));
        if (t.Source is { } source)
        {
            lines.Add($"_{Escape(words.Source)}:_ {Escape(source)}");
        }

        if (lines.Count > 0)
        {
            Line($"#align(center, block(text(size: 0.8em)[{string.Join(" \\\n", lines)}]))");
        }
    }

    private static string Cell(DocCell cell, string kind)
    {
        var style = cell.Style;
        string text = Escape(cell.Text);
        bool bold = style?.Bold == true || kind is "group" or "total" or "subtotal";
        if (bold && text.Length > 0)
        {
            text = $"#strong[{text}]";
        }

        if (style?.Italic == true && text.Length > 0)
        {
            text = $"#emph[{text}]";
        }

        if (style?.Color is { } color && Rgb(color) is { } fill)
        {
            text = $"#text(fill: {fill})[{text}]";
        }

        if (style?.Bar is double bar)
        {
            text = $"#box(width: {Num(Math.Clamp(bar, 0, 1) * 60)}pt, height: 0.7em, fill: rgb(\"#6aabf1\")) #box(width: {Num((1 - Math.Clamp(bar, 0, 1)) * 60)}pt) {text}";
        }

        var args = new List<string>();
        if (cell.Span > 1)
        {
            args.Add($"colspan: {cell.Span}");
        }

        if (style?.Background is { } background && Rgb(background) is { } bg)
        {
            args.Add($"fill: {bg}");
        }

        if (style?.Align is "left" or "right" or "center")
        {
            args.Add($"align: {style.Align}");
        }

        return args.Count == 0 ? $"[{text}]" : $"table.cell({string.Join(", ", args)})[{text}]";
    }

    private static string? Rgb(string color)
        => color.StartsWith('#') && color.Length is 4 or 7 && color[1..].All(char.IsAsciiHexDigit) ? $"rgb(\"{color}\")" : null;

    // ----- inlines -----

    private void Inlines(IEnumerable<DocInline> inlines, bool lineStart = false)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case DocText t:
                    string text = Escape(t.Text);
                    if (lineStart && text.Length > 0 && (text[0] is '-' or '+' or '=' || StartsEnum(text)))
                    {
                        text = "\\" + text;
                    }

                    sb.Append(text);
                    break;
                case DocStrong s:
                    sb.Append("#strong[");
                    Inlines(s.Inlines);
                    sb.Append(']');
                    break;
                case DocEmphasis e:
                    sb.Append("#emph[");
                    Inlines(e.Inlines);
                    sb.Append(']');
                    break;
                case DocInlineCode c:
                    sb.Append("#raw(").Append(Str(c.Code)).Append(')');
                    break;
                case DocLink l:
                    sb.Append("#link(").Append(Str(l.Url)).Append(")[");
                    Inlines(l.Inlines);
                    sb.Append(']');
                    break;
                case DocInlineMath m:
                    sb.Append('$').Append(m.Math.Trim()).Append('$');
                    break;
                case DocRef r when !o.Numbering && doc.Numbers.Labels.TryGetValue(r.Label, out var section) && section.Text.StartsWith('“'):
                    // Typst can only refer to sections that have numbers
                    sb.Append("#link(label(").Append(Str(r.Label)).Append("))[").Append(Escape(section.Text)).Append(']');
                    break;
                case DocRef r:
                    sb.Append("#ref(label(").Append(Str(r.Label)).Append("))");
                    break;
                case DocCites c:
                    foreach (string key in c.Keys)
                    {
                        sb.Append("#cite(label(").Append(Str(key)).Append("))");
                    }

                    break;
                case DocFootnote f:
                    sb.Append(inCaption ? "#context if not in-outline.get() [#footnote[" : "#footnote[");
                    Blocks(f.Blocks, 1);
                    TrimEnd();
                    sb.Append(inCaption ? "]]" : "]");
                    break;
            }

            lineStart = false;
        }
    }

    private static bool StartsEnum(string text)
    {
        int digits = text.TakeWhile(char.IsAsciiDigit).Count();
        return digits > 0 && digits < text.Length && text[digits] == '.';
    }

    /// <summary>Text as Typst markup that shows it as written.</summary>
    public static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case '\\' or '#' or '*' or '_' or '`' or '$' or '<' or '>' or '@' or '[' or ']' or '~':
                    sb.Append('\\').Append(c);
                    break;
                case '/' when i + 1 < text.Length && text[i + 1] is '/' or '*':
                    sb.Append("\\/");
                    break;
                case '\n':
                    sb.Append(' ');
                    break;
                case '\r':
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>A Typst string literal.</summary>
    public static string Str(string text)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in text)
        {
            sb.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "",
                '\t' => "\\t",
                _ => c.ToString(),
            });
        }

        return sb.Append('"').ToString();
    }

    private static string LabelText(string? label) => label is null ? "" : $" <{label}>";

    private static string Space(string math) => " " + math.Trim() + " ";

    private static string Mm(double mm) => Num(mm) + "mm";

    private static string Num(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);

    private void Line(string text = "") => sb.Append(text).Append('\n');

    private void TrimEnd()
    {
        while (sb.Length > 0 && char.IsWhiteSpace(sb[^1]))
        {
            sb.Length--;
        }
    }
}
