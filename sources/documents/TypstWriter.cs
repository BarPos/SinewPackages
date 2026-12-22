using System.Globalization;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document as Typst markup, which the bundled Typst turns into PDF. Pictures are written as files
/// next to the markup and named by <see cref="ImageName"/>; the bibliography is read from <c>references.bib</c>
/// in the same folder.
/// </summary>
public sealed class TypstWriter
{
    public const string BibFile = "references.bib";

    private readonly Prepared doc;
    private readonly Options o;
    private readonly Words words;
    private readonly StringBuilder sb = new();
    private readonly Func<int, string> imageName;

    private TypstWriter(Prepared doc, Func<int, string> imageName)
    {
        this.doc = doc;
        o = doc.Options;
        words = Words.For(o.Lang);
        this.imageName = imageName;
    }

    /// <summary>The pictures the markup refers to, by the file name it uses.</summary>
    public List<(string Name, byte[] Data)> Images { get; } = [];

    /// <summary>The markup, and the pictures to write next to it.</summary>
    public static (string Markup, List<(string Name, byte[] Data)> Images) Write(Prepared doc, Func<int, string>? imageName = null)
    {
        var writer = new TypstWriter(doc, imageName ?? (n => $"image-{n}"));
        writer.Document();
        return (writer.sb.ToString(), writer.Images);
    }

    /// <summary>The usual image name: <c>image-1</c>, <c>image-2</c>…</summary>
    public static string ImageName(int n) => $"image-{n}";

    private double TextWidthPt
    {
        get
        {
            var (w, _) = o.PaperSize();
            return (w - 2 * o.Margin) / o.Columns * 72 / 25.4;
        }
    }

    private void Document()
    {
        Preamble();
        switch (o.Template)
        {
            case "letter":
                Letter();
                break;
            case "memo":
                Memo();
                break;
            default:
                TitleBlock();
                if (o.Toc)
                {
                    Line($"#outline(title: {Str(words.Contents)})");
                    Line(o.TitlePage ? "#pagebreak()" : "");
                }

                break;
        }

        Blocks(doc.Blocks, 1);
        if (doc.Cites)
        {
            Line();
            Line($"#bibliography({Str(BibFile)}, title: {Str(words.References)}, style: {Str(TypstStyle(o.Style))})");
        }

        if (o.Template is "letter" && o.Signature is { } signature)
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

    private static string TypstStyle(string style) => style switch
    {
        "harvard" => "harvard-cite-them-right",
        "apa" => "american-psychological-association",
        _ => style,
    };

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

        meta.Add("date: none");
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
        Line(o.Numbering ? "#set heading(numbering: \"1.1\")" : "#set heading(numbering: none)");
        Line("#set math.equation(numbering: \"(1)\")");
        Line("#show raw.where(block: true): set block(fill: luma(246), inset: 8pt, radius: 2pt, width: 100%)");
        Line("#show raw: set text(font: \"DejaVu Sans Mono\", size: 0.9em)");
        Line("#show link: set text(fill: rgb(\"#1f4e9a\"))");
        Line("#show figure.where(kind: table): set figure.caption(position: top)");
        if (o.Template == "report")
        {
            Line("#show heading.where(level: 1): it => { pagebreak(weak: true); v(2em); text(size: 1.6em, it); v(1em) }");
        }

        Line();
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
            if (o.Abstract is { } a)
            {
                Abstract(a);
            }

            return;
        }

        Line(o.Columns > 1 ? "#place(top + center, float: true, scope: \"parent\", clearance: 2em)[" : "#align(center)[");
        TitleLines(1.7);
        if (o.Abstract is { } abs)
        {
            Abstract(abs);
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

    private void Abstract(string text)
    {
        Line("#v(1em)");
        Line("#block(width: 85%)[#set align(left); #set text(size: 0.9em)");
        Line($"#align(center)[*{Escape(words.Abstract)}*] #v(0.2em)");
        Inlines(Markup.Inlines(text, full: true));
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
        var rows = new List<(string, string)>();
        void Row(string label, IEnumerable<string> values)
        {
            string value = string.Join(", ", values);
            if (value.Length > 0)
            {
                rows.Add((label, value));
            }
        }

        Row(words.To, o.To);
        Row(words.From, o.From.Count > 0 ? o.From : o.Authors);
        Row(words.Date, o.Date is null ? [] : [o.Date]);
        Row(words.Subject, o.Subject is null ? [] : [o.Subject]);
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
                Table(t);
                break;
            case DocRaw { Format: "typst" } raw:
                Line(raw.Text);
                break;
            case DocRaw raw:
                Line($"#text(fill: luma(110), style: \"italic\")[{Escape($"[This part is only in the {raw.Format.ToUpperInvariant()} version.]")}]");
                break;
            case DocMarkdown md:
                Blocks(Markup.Markdown(md.Markdown), level);
                break;
            case DocPageBreak:
                Line("#pagebreak(weak: true)");
                break;
            case DocContents:
                Line($"#outline(title: {Str(words.Contents)})");
                break;
        }
    }

    private void Figure(DocBlock body, IReadOnlyList<DocInline>? caption, string? label)
    {
        bool table = body is DocTable;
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
            Inlines(caption);
            sb.Append("],");
        }

        sb.Append(table ? " kind: table" : " kind: image");
        Line(")" + LabelText(label));
        if (body is DocTable { Subtitle: not null } or DocTable { Notes: not null } or DocTable { Source: not null })
        {
            TableNotes((DocTable)body);
        }
    }

    private string Image(SinewPicture picture)
    {
        string extension = picture.Mime == SinewPicture.Svg ? "svg" : "png";
        string name = imageName(Images.Count + 1) + "." + extension;
        Images.Add((name, picture.Data));
        double widthPt = picture.Width * 0.75;
        string width = widthPt <= 0 || widthPt > TextWidthPt ? "100%" : Num(widthPt) + "pt";
        string alt = picture.Alt is { } a ? ", alt: " + Str(a) : "";
        return $"image({Str(name)}, width: {width}{alt})";
    }

    private void Table(DocTable t, bool inFigure = false)
    {
        int n = t.Columns.Count;
        string align = string.Join(", ", t.Columns.Select(c => c.Align switch { "right" => "right", "center" => "center", _ => "left" }));
        Line($"{(inFigure ? "" : "#")}table(columns: {n}, align: ({align},), stroke: none, inset: (x: 5pt, y: 3.5pt),");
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
            lines.Add("_Source:_ " + Escape(source));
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
                case DocRef r:
                    sb.Append("#ref(label(").Append(Str(r.Label)).Append("))");
                    break;
                case DocCite c:
                    sb.Append("#cite(label(").Append(Str(c.Key)).Append("))");
                    break;
                case DocFootnote f:
                    sb.Append("#footnote[");
                    Blocks(f.Blocks, 1);
                    TrimEnd();
                    sb.Append(']');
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
