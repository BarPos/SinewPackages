using System.Globalization;
using System.IO.Compression;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document as a Word .docx file (Office Open XML), built here without Word: styles Word users can
/// change, real headings (so Word's navigation and contents work), numbered captions, footnotes, bookmarks for
/// cross-references, booktabs-style tables, pictures (SVG drawn as PNG by Typst), and maths drawn
/// by Typst as pictures.
/// </summary>
public sealed class DocxWriter
{
    private const double MathSize = 11;

    private readonly Options o;
    private readonly Words words;
    private readonly Numbers numbers;
    private readonly Bibliography? bibliography;
    private readonly MathPictures maths;
    private readonly StringBuilder body = new();
    private readonly List<string> footnotes = [];
    private readonly List<(string Id, string Type, string Target, bool External)> relations = [];
    private readonly List<(string Name, byte[] Data)> media = [];
    private readonly List<string> numberingInstances = [];
    private readonly Dictionary<SinewPicture, byte[]?> pngCopies = new(ReferenceEqualityComparer.Instance);
    private int bookmarks;
    private int drawings;
    private bool inFootnote;

    private DocxWriter(Prepared doc)
    {
        o = doc.Options;
        words = Words.For(o.Lang);
        numbers = new Numbers(doc.Blocks, o.Numbering, words);
        bibliography = doc.Bibliography;
        maths = MathPictures.Draw(doc.Blocks, o, "png", MathSize);
        PrepareSvgCopies(doc.Blocks);
    }

    public static byte[] Write(Prepared doc)
    {
        var w = new DocxWriter(doc);
        w.Document(doc);
        return w.Package(doc);
    }

    private string Relation(string type, string target, bool external = false)
    {
        string id = "rId" + (relations.Count + 10).ToString(CultureInfo.InvariantCulture);
        relations.Add((id, type, target, external));
        return id;
    }

    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelLink = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";

    // ----- document -----

    private void Document(Prepared doc)
    {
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
                break;
        }

        if (o.Toc)
        {
            Contents(doc.Blocks);
            if (o.TitlePage || o.Template == "report")
            {
                PageBreak();
            }
        }

        Blocks(doc.Blocks, 1, list: null);
        if (o.Template == "letter" && o.Signature is { } signature)
        {
            Para("Normal", Runs(signature.Split('\n')), spacingBefore: 720);
        }

        if (bibliography is not null && doc.Cites)
        {
            Para("Heading1", Run(words.References));
            foreach (var (label, _, runs) in bibliography.List())
            {
                var sb = new StringBuilder();
                if (label is not null)
                {
                    sb.Append(Run(label + "\t"));
                }

                foreach (var (text, italic) in runs)
                {
                    sb.Append(Run(text, italic: italic));
                }

                Para("Bibliography", sb.ToString());
            }
        }

        if (doc.Sources.Count > 0)
        {
            Para("SourcesHeading", Run(words.Sources));
            foreach (string source in doc.Sources)
            {
                Para("Sources", Run(source));
            }
        }
    }

    private void TitleBlock()
    {
        if (o.Title is { } title)
        {
            Para("Title", Run(title));
        }

        if (o.Subtitle is { } subtitle)
        {
            Para("Subtitle", Run(subtitle));
        }

        if (o.Authors.Count > 0)
        {
            Para("Author", string.Join(Run("\t"), o.Authors.Select(a => Run(a))).Replace(Run("\t"), "<w:r><w:t xml:space=\"preserve\">     </w:t></w:r>", StringComparison.Ordinal));
        }

        if (o.Date is { } date)
        {
            Para("Date", Run(date));
        }

        if (o.Abstract is { } abs)
        {
            Para("AbstractTitle", Run(words.Abstract));
            Para("Abstract", Inlines(Markup.Inlines(abs, full: true)));
        }

        if (o.TitlePage && (o.Title is not null || o.Authors.Count > 0))
        {
            // the title page is a section of its own with no header or footer, centred on the page
            body.Append("<w:p><w:pPr><w:sectPr>").Append(PageSettings(titlePage: true)).Append("<w:vAlign w:val=\"center\"/></w:sectPr></w:pPr></w:p>");
        }
    }

    private void Letter()
    {
        if (o.From.Count > 0)
        {
            Para("Normal", Runs(o.From), align: "right");
        }

        if (o.To.Count > 0)
        {
            Para("Normal", Runs(o.To), spacingBefore: 360);
        }

        if (o.Date is { } date)
        {
            Para("Normal", Run(date), align: "right", spacingBefore: 240);
        }

        if ((o.Subject ?? o.Title) is { } subject)
        {
            Para("Normal", Run(subject, bold: true), spacingBefore: 240);
        }
    }

    private void Memo()
    {
        Para("Title", Run(o.Title ?? words.Memo), align: "left");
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
        foreach (var (label, value) in rows)
        {
            Para("Normal", Run(label + ":", bold: true) + Run("\t" + value), tabs: [1440], spacingAfter: 40);
        }

        body.Append("<w:p><w:pPr><w:pBdr><w:bottom w:val=\"single\" w:sz=\"12\" w:space=\"1\" w:color=\"1D1D1F\"/></w:pBdr><w:spacing w:after=\"240\"/></w:pPr></w:p>");
    }

    private void Contents(IEnumerable<DocBlock> blocks)
    {
        Para("TOCHeading", Run(words.Contents));
        // a TOC field Word fills in with page numbers when it is updated; until then, the headings as links
        body.Append("<w:p><w:pPr><w:pStyle w:val=\"TOC1\"/></w:pPr><w:r><w:fldChar w:fldCharType=\"begin\" w:dirty=\"true\"/></w:r>")
            .Append("<w:r><w:instrText xml:space=\"preserve\"> TOC \\o \"1-3\" \\h \\z \\u </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r></w:p>");
        void Walk(IEnumerable<DocBlock> items, int level)
        {
            foreach (var s in items.OfType<DocSection>())
            {
                if (level <= 3)
                {
                    string text = (o.Numbering && numbers.Of(s) is { } n ? n + "  " : "") + s.Title;
                    body.Append("<w:p><w:pPr><w:pStyle w:val=\"TOC").Append(level).Append("\"/></w:pPr>")
                        .Append("<w:hyperlink w:anchor=\"").Append(SectionBookmark(s)).Append("\" w:history=\"1\">").Append(Run(text)).Append("</w:hyperlink></w:p>");
                }

                Walk(s.Blocks, level + 1);
            }
        }

        Walk(blocks, 1);
        body.Append("<w:p><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p>");
    }

    private string SectionBookmark(DocSection s) => s.Label is { } label ? Numbers.Anchor(label).Replace('-', '_') : "_sec_" + (numbers.Of(s) ?? "x").Replace('.', '_');

    private static string Bookmark(string label) => Numbers.Anchor(label).Replace('-', '_');

    // ----- blocks -----

    private void Blocks(IEnumerable<DocBlock> blocks, int level, (string Num, int Depth)? list)
    {
        foreach (var block in blocks)
        {
            Block(block, level, list);
        }
    }

    private void Block(DocBlock block, int level, (string Num, int Depth)? list)
    {
        switch (block)
        {
            case DocParagraph p:
                Para(list is null ? "Normal" : "ListParagraph", Inlines(p.Inlines), list: list);
                break;
            case DocSection s:
                string bookmark = SectionBookmark(s);
                string number = o.Numbering && numbers.Of(s) is { } n ? n + "\u2003" : "";
                Para($"Heading{Math.Min(level, 6)}", BookmarkAround(bookmark, Run(number + s.Title)));
                Blocks(s.Blocks, level + 1, null);
                break;
            case DocList l:
            {
                int depth = list is { } outer ? outer.Depth + 1 : 0;
                string num = NewList(l.Ordered);
                foreach (var item in l.Items)
                {
                    bool first = true;
                    foreach (var part in item)
                    {
                        if (first && part is DocParagraph para)
                        {
                            Para("ListParagraph", Inlines(para.Inlines), list: (num, Math.Min(depth, 8)));
                        }
                        else if (part is DocList)
                        {
                            Block(part, level, (num, depth));
                        }
                        else
                        {
                            Block(part, level, null);
                        }

                        first = false;
                    }
                }

                break;
            }

            case DocCode c:
                foreach (string line in c.Code.Replace("\r", "", StringComparison.Ordinal).Split('\n'))
                {
                    Para("Code", Run(line.Length == 0 ? " " : line));
                }

                Para("CodeEnd", "");
                break;
            case DocMath m:
                Equation(m);
                break;
            case DocQuote q:
                foreach (var part in q.Blocks)
                {
                    if (part is DocParagraph qp)
                    {
                        Para("Quote", Inlines(qp.Inlines));
                    }
                    else
                    {
                        Block(part, level, null);
                    }
                }

                break;
            case DocImage i:
                Para("Picture", Picture(i.Picture, 0));
                break;
            case DocFigure f:
                Figure(f);
                break;
            case DocTable t:
                Table(t, numbers.Of(t), t.Title is null ? null : Run(t.Title), t.Label);
                break;
            case DocRaw raw:
                Para("Normal", Run($"[This part is only in the {raw.Format.ToUpperInvariant()} version.]", italic: true));
                break;
            case DocMarkdown md:
                Blocks(Markup.Markdown(md.Markdown), level, list);
                break;
            case DocPageBreak:
                PageBreak();
                break;
            case DocContents:
                break;
        }
    }

    private string NewList(bool ordered)
    {
        numberingInstances.Add(ordered ? "2" : "1");
        return (numberingInstances.Count).ToString(CultureInfo.InvariantCulture);
    }

    private void PageBreak() => body.Append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");

    private void Equation(DocMath m)
    {
        string number = numbers.Of(m) is { } n ? $"({n})" : "";
        string content = maths.Of(m.Math, display: true) is { } drawn
            ? Picture(drawn.Data, "image/png", drawn.Width, drawn.Height, m.Math.Trim(), 0)
            : Run(m.Math.Trim(), italic: true, font: "Cambria Math");
        var (pageW, _) = o.PaperSize();
        int width = (int)((pageW - 2 * o.Margin) / o.Columns * 56.6929);
        string text = Run("\t") + content + (number.Length > 0 ? Run("\t" + number) : "");
        if (m.Label is { } label)
        {
            text = BookmarkAround(Bookmark(label), text);
        }

        body.Append("<w:p><w:pPr><w:pStyle w:val=\"Equation\"/><w:tabs><w:tab w:val=\"center\" w:pos=\"")
            .Append(width / 2).Append("\"/><w:tab w:val=\"right\" w:pos=\"").Append(width).Append("\"/></w:tabs></w:pPr>").Append(text).Append("</w:p>");
    }

    private void Figure(DocFigure f)
    {
        string? number = numbers.Of(f);
        if (f.Body is DocTable table)
        {
            Table(table, number, f.Caption is not null ? Inlines(f.Caption) : table.Title is null ? null : Run(table.Title), f.Label ?? table.Label);
            return;
        }

        if (f.Body is DocImage image)
        {
            Para("Picture", Picture(image.Picture, 0), keepNext: true);
        }
        else
        {
            Block(f.Body, 3, null);
        }

        string caption = Run($"{words.Figure} {number}{(f.Caption is null ? "" : ":")}", bold: true) + (f.Caption is null ? "" : Run(" ") + Inlines(f.Caption));
        Para("Caption", f.Label is { } label ? BookmarkAround(Bookmark(label), caption) : caption);
    }

    private void Table(DocTable t, string? number, string? caption, string? label)
    {
        if (number is not null || caption is not null)
        {
            string text = (number is null ? "" : Run($"{words.Table} {number}{(caption is null ? "" : ":")}", bold: true) + (caption is null ? "" : Run(" "))) + (caption ?? "");
            if (t.Subtitle is { } sub)
            {
                text += "<w:r><w:br/></w:r>" + Run(sub, color: "5B5B66");
            }

            Para("TableCaption", label is null ? text : BookmarkAround(Bookmark(label), text), keepNext: true);
        }

        int n = t.Columns.Count;
        var (pageW, _) = o.PaperSize();
        var widths = ColumnWidths(t);
        body.Append("<w:tbl><w:tblPr><w:tblStyle w:val=\"SinewTable\"/><w:tblW w:w=\"").Append(widths.Sum()).Append("\" w:type=\"dxa\"/><w:jc w:val=\"center\"/>")
            .Append("<w:tblLayout w:type=\"fixed\"/><w:tblLook w:val=\"04A0\" w:firstRow=\"1\" w:lastRow=\"0\" w:firstColumn=\"0\" w:lastColumn=\"0\" w:noHBand=\"1\" w:noVBand=\"1\"/></w:tblPr><w:tblGrid>");
        foreach (int width in widths)
        {
            body.Append("<w:gridCol w:w=\"").Append(width).Append("\"/>");
        }

        body.Append("</w:tblGrid>");
        var spannerLevels = (t.Spanners ?? []).Select(s => s.Level).Distinct().OrderDescending().ToList();
        bool firstHeader = true;
        foreach (int lvl in spannerLevels)
        {
            body.Append("<w:tr><w:trPr><w:tblHeader/><w:cantSplit/></w:trPr>");
            int column = 0;
            foreach (var s in t.Spanners!.Where(s => s.Level == lvl).OrderBy(s => s.First))
            {
                for (; column < s.First; column++)
                {
                    Cell("", "center", top: firstHeader ? 12 : 0, bottom: 0, span: 1, header: true);
                }

                Cell(Run(s.Label, bold: true), "center", top: firstHeader ? 12 : 0, bottom: 4, span: s.Last - s.First + 1, header: true);
                column = s.Last + 1;
            }

            for (; column < n; column++)
            {
                Cell("", "center", top: firstHeader ? 12 : 0, bottom: 0, span: 1, header: true);
            }

            body.Append("</w:tr>");
            firstHeader = false;
        }

        body.Append("<w:tr><w:trPr><w:tblHeader/><w:cantSplit/></w:trPr>");
        foreach (var c in t.Columns)
        {
            Cell(Run(c.Label, bold: true), c.Align, top: firstHeader ? 12 : 0, bottom: 6, span: 1, header: true);
        }

        body.Append("</w:tr>");
        for (int r = 0; r < t.Rows.Count; r++)
        {
            var row = t.Rows[r];
            bool last = r == t.Rows.Count - 1;
            int top = row.Kind switch { "total" => 6, "subtotal" => 3, _ => 0 };
            body.Append("<w:tr><w:trPr><w:cantSplit/></w:trPr>");
            int column = 0;
            foreach (var cell in row.Cells)
            {
                var style = cell.Style;
                string align = style?.Align ?? (column < n ? t.Columns[column].Align : "left");
                bool bold = style?.Bold == true || row.Kind is "group" or "total" or "subtotal";
                string text = Run(cell.Text, bold: bold, italic: style?.Italic == true, color: Hex(style?.Color));
                if (style?.Bar is double bar)
                {
                    int filled = (int)Math.Round(Math.Clamp(bar, 0, 1) * 12);
                    text = Run(new string('█', filled), color: "6AABF1", size: 14) + Run(new string(' ', 12 - filled) + " ", size: 14) + text;
                }

                Cell(text, align, top, last ? 12 : 0, Math.Max(1, cell.Span), header: false, fill: Hex(style?.Background));
                column += Math.Max(1, cell.Span);
            }

            body.Append("</w:tr>");
        }

        body.Append("</w:tbl>");
        var notes = (t.Notes ?? []).ToList();
        if (t.Source is { } source)
        {
            notes.Add("Source: " + source);
        }

        foreach (string note in notes)
        {
            Para("TableNote", Run(note));
        }

        Para("AfterTable", "");
    }

    /// <summary>Column widths in twips from the longest text in each column, shrunk to fit the page when needed.</summary>
    private List<int> ColumnWidths(DocTable t)
    {
        int n = t.Columns.Count;
        var chars = t.Columns.Select(c => (double)c.Label.Length * 1.1).ToList();
        foreach (var row in t.Rows)
        {
            int column = 0;
            foreach (var cell in row.Cells)
            {
                if (cell.Span <= 1 && column < n)
                {
                    chars[column] = Math.Max(chars[column], cell.Text.Length + (cell.Style?.Bar is not null ? 8 : 0));
                }

                column += Math.Max(1, cell.Span);
            }
        }

        // about a tenth of an inch per character at table size, plus the cell margins
        double perChar = o.Size * 0.9 * 10.5;
        var widths = chars.Select(c => Math.Max(c, 3) * perChar + 300).ToList();
        var (pageW, _) = o.PaperSize();
        double available = (pageW - 2 * o.Margin) / o.Columns * 56.6929;
        double total = widths.Sum();
        if (total > available)
        {
            widths = [.. widths.Select(w => w * available / total)];
        }

        return [.. widths.Select(w => (int)Math.Round(w))];
    }

    private void Cell(string content, string align, int top, int bottom, int span, bool header, string? fill = null)
    {
        body.Append("<w:tc><w:tcPr>");
        if (span > 1)
        {
            body.Append("<w:gridSpan w:val=\"").Append(span).Append("\"/>");
        }

        body.Append("<w:tcBorders>");
        body.Append(top > 0 ? $"<w:top w:val=\"single\" w:sz=\"{top}\" w:space=\"0\" w:color=\"1D1D1F\"/>" : "<w:top w:val=\"nil\"/>");
        body.Append("<w:left w:val=\"nil\"/>");
        body.Append(bottom > 0 ? $"<w:bottom w:val=\"single\" w:sz=\"{bottom}\" w:space=\"0\" w:color=\"1D1D1F\"/>" : "<w:bottom w:val=\"nil\"/>");
        body.Append("<w:right w:val=\"nil\"/></w:tcBorders>");
        if (fill is not null)
        {
            body.Append("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"").Append(fill).Append("\"/>");
        }

        body.Append("</w:tcPr><w:p><w:pPr><w:pStyle w:val=\"").Append(header ? "TableHeader" : "TableText").Append("\"/><w:jc w:val=\"")
            .Append(align switch { "right" => "right", "center" => "center", _ => "left" }).Append("\"/></w:pPr>").Append(content).Append("</w:p></w:tc>");
    }

    private static string? Hex(string? color)
        => color is not null && color.StartsWith('#') && color[1..].All(char.IsAsciiHexDigit)
            ? color.Length == 7 ? color[1..].ToUpperInvariant() : color.Length == 4 ? string.Concat(color[1..].Select(c => $"{c}{c}")).ToUpperInvariant() : null
            : null;

    // ----- paragraphs and runs -----

    private void Para(string style, string runs, string? align = null, int? spacingBefore = null, int? spacingAfter = null,
        (string Num, int Depth)? list = null, bool keepNext = false, int[]? tabs = null)
    {
        body.Append("<w:p><w:pPr><w:pStyle w:val=\"").Append(style).Append("\"/>");
        if (keepNext)
        {
            body.Append("<w:keepNext/>");
        }

        if (list is { } l)
        {
            body.Append("<w:numPr><w:ilvl w:val=\"").Append(l.Depth).Append("\"/><w:numId w:val=\"").Append(l.Num).Append("\"/></w:numPr>");
        }

        if (tabs is not null)
        {
            body.Append("<w:tabs>").Append(string.Concat(tabs.Select(t => $"<w:tab w:val=\"left\" w:pos=\"{t}\"/>"))).Append("</w:tabs>");
        }

        if (spacingBefore is not null || spacingAfter is not null)
        {
            body.Append("<w:spacing").Append(spacingBefore is int b ? $" w:before=\"{b}\"" : "").Append(spacingAfter is int a ? $" w:after=\"{a}\"" : "").Append("/>");
        }

        if (align is not null)
        {
            body.Append("<w:jc w:val=\"").Append(align).Append("\"/>");
        }

        body.Append("</w:pPr>").Append(runs).Append("</w:p>");
    }

    private string BookmarkAround(string name, string runs)
    {
        int id = ++bookmarks;
        return $"<w:bookmarkStart w:id=\"{id}\" w:name=\"{X(name)}\"/>{runs}<w:bookmarkEnd w:id=\"{id}\"/>";
    }

    private static string Runs(IEnumerable<string> lines) => string.Join("<w:r><w:br/></w:r>", lines.Select(l => Run(l)));

    private static string Run(string text, bool bold = false, bool italic = false, string? color = null, string? font = null, int? size = null,
        string? style = null, bool code = false, int? position = null)
    {
        var sb = new StringBuilder("<w:r>");
        if (bold || italic || color is not null || font is not null || size is not null || style is not null || code || position is not null)
        {
            sb.Append("<w:rPr>");
            if (style is not null)
            {
                sb.Append("<w:rStyle w:val=\"").Append(style).Append("\"/>");
            }

            if (code)
            {
                sb.Append("<w:rStyle w:val=\"InlineCode\"/>");
            }

            if (font is not null)
            {
                sb.Append("<w:rFonts w:ascii=\"").Append(X(font)).Append("\" w:hAnsi=\"").Append(X(font)).Append("\"/>");
            }

            if (bold)
            {
                sb.Append("<w:b/>");
            }

            if (italic)
            {
                sb.Append("<w:i/>");
            }

            if (color is not null)
            {
                sb.Append("<w:color w:val=\"").Append(color).Append("\"/>");
            }

            if (position is int p)
            {
                sb.Append("<w:position w:val=\"").Append(p).Append("\"/>");
            }

            if (size is int s)
            {
                sb.Append("<w:sz w:val=\"").Append(s).Append("\"/>");
            }

            sb.Append("</w:rPr>");
        }

        // tabs and line breaks inside text become Word's own
        var parts = text.Replace("\r", "", StringComparison.Ordinal).Split('\t');
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                sb.Append("<w:tab/>");
            }

            var lines = parts[i].Split('\n');
            for (int j = 0; j < lines.Length; j++)
            {
                if (j > 0)
                {
                    sb.Append("<w:br/>");
                }

                if (lines[j].Length > 0)
                {
                    sb.Append("<w:t xml:space=\"preserve\">").Append(X(lines[j])).Append("</w:t>");
                }
            }
        }

        return sb.Append("</w:r>").ToString();
    }

    private string Inlines(IEnumerable<DocInline> inlines, bool bold = false, bool italic = false)
    {
        var sb = new StringBuilder();
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case DocText t:
                    sb.Append(Run(t.Text.Replace('\n', ' '), bold, italic));
                    break;
                case DocStrong s:
                    sb.Append(Inlines(s.Inlines, true, italic));
                    break;
                case DocEmphasis e:
                    sb.Append(Inlines(e.Inlines, bold, true));
                    break;
                case DocInlineCode c:
                    sb.Append(Run(c.Code, bold, italic, code: true));
                    break;
                case DocLink l:
                    string id = Relation(RelLink, l.Url, external: true);
                    sb.Append("<w:hyperlink r:id=\"").Append(id).Append("\" w:history=\"1\">");
                    sb.Append(Inlines(l.Inlines, bold, italic).Replace("<w:r>", "<w:r><w:rPr><w:rStyle w:val=\"Hyperlink\"/></w:rPr>", StringComparison.Ordinal)
                        .Replace("</w:rPr><w:rPr>", "", StringComparison.Ordinal));
                    sb.Append("</w:hyperlink>");
                    break;
                case DocInlineMath m:
                    if (maths.Of(m.Math, display: false) is { } drawn)
                    {
                        sb.Append(Picture(drawn.Data, "image/png", drawn.Width, drawn.Height, m.Math.Trim(), drawn.Descent));
                    }
                    else
                    {
                        sb.Append(Run(m.Math.Trim(), italic: true, font: "Cambria Math"));
                    }

                    break;
                case DocRef r:
                    if (numbers.Labels.TryGetValue(r.Label, out var target))
                    {
                        sb.Append("<w:hyperlink w:anchor=\"").Append(Bookmark(r.Label)).Append("\" w:history=\"1\">").Append(Run(target.Text, bold, italic)).Append("</w:hyperlink>");
                    }
                    else
                    {
                        sb.Append(Run("@" + r.Label, bold, italic));
                    }

                    break;
                case DocCite c:
                    sb.Append(Run(bibliography?.Cite(c.Key) ?? "[@" + c.Key + "]", bold, italic));
                    break;
                case DocFootnote f when inFootnote:
                    // Word has no footnotes inside footnotes: the inner one goes in brackets
                    sb.Append(Run(" (", bold, italic)).Append(Inlines(f.Blocks.OfType<DocParagraph>().SelectMany(p => p.Inlines), bold, italic)).Append(Run(")", bold, italic));
                    break;
                case DocFootnote f:
                    sb.Append(Footnote(f));
                    break;
            }
        }

        return sb.ToString();
    }

    private string Footnote(DocFootnote f)
    {
        int id = footnotes.Count + 1;
        inFootnote = true;
        var sb = new StringBuilder($"<w:footnote w:id=\"{id}\">");
        bool first = true;
        foreach (var block in f.Blocks)
        {
            var inlines = block is DocParagraph p ? p.Inlines : [new DocText(Content.PlainText([block]))];
            sb.Append("<w:p><w:pPr><w:pStyle w:val=\"FootnoteText\"/></w:pPr>");
            if (first)
            {
                sb.Append("<w:r><w:rPr><w:rStyle w:val=\"FootnoteReference\"/></w:rPr><w:footnoteRef/></w:r><w:r><w:t xml:space=\"preserve\"> </w:t></w:r>");
                first = false;
            }

            sb.Append(Inlines(inlines)).Append("</w:p>");
        }

        inFootnote = false;
        footnotes.Add(sb.Append("</w:footnote>").ToString());
        return $"<w:r><w:rPr><w:rStyle w:val=\"FootnoteReference\"/></w:rPr><w:footnoteReference w:id=\"{id}\"/></w:r>";
    }

    // ----- pictures -----

    private void PrepareSvgCopies(IEnumerable<DocBlock> blocks)
    {
        // Word pictures are PNG: Typst draws every SVG picture as one, in one run
        var svgs = new List<SinewPicture>();
        void Walk(IEnumerable<DocBlock> items)
        {
            foreach (var block in items)
            {
                switch (block)
                {
                    case DocImage { Picture.Mime: SinewPicture.Svg } i:
                        svgs.Add(i.Picture);
                        break;
                    case DocFigure f:
                        Walk([f.Body]);
                        break;
                    case DocSection s:
                        Walk(s.Blocks);
                        break;
                    case DocQuote q:
                        Walk(q.Blocks);
                        break;
                    case DocList l:
                        foreach (var item in l.Items)
                        {
                            Walk(item);
                        }

                        break;
                }
            }
        }

        Walk(blocks);
        var files = svgs.Select((p, i) => ($"picture-{i}.svg", p.Data)).ToList();
        var pieces = svgs.Select((p, i) => $"#image(\"picture-{i}.svg\", width: {Num(Math.Max(1, p.Width) * 0.75)}pt)").ToList();
        var drawn = svgs.Count == 0 ? [] : Typst.Pieces(pieces, "png", o, 10, files);
        for (int i = 0; i < svgs.Count; i++)
        {
            pngCopies[svgs[i]] = drawn?[i];
        }
    }

    private string Picture(SinewPicture picture, double descent)
    {
        double widthPt = picture.Width > 0 ? picture.Width * 0.75 : 300;
        double heightPt = picture.Height > 0 ? picture.Height * 0.75 : widthPt * 0.6;
        var (pageW, _) = o.PaperSize();
        double maxPt = (pageW - 2 * o.Margin) / o.Columns * 72 / 25.4;
        if (widthPt > maxPt)
        {
            heightPt *= maxPt / widthPt;
            widthPt = maxPt;
        }

        if (picture.Mime == SinewPicture.Svg)
        {
            byte[]? png = pngCopies.GetValueOrDefault(picture);
            if (png is null)
            {
                return Run("[picture: " + (picture.Alt ?? "SVG") + "]", italic: true);
            }

            // only the PNG copy: Word and LibreOffice draw some SVG (such as charts' invisible hover marks) differently
            return Picture(png, "image/png", widthPt, heightPt, picture.Alt ?? "", descent);
        }

        return Picture(picture.Data, picture.Mime, widthPt, heightPt, picture.Alt ?? "", descent);
    }

    private string Picture(byte[] data, string mime, double widthPt, double heightPt, string alt, double descent)
    {
        int n = ++drawings;
        string ext = mime == "image/jpeg" ? "jpeg" : "png";
        string name = $"image{n}.{ext}";
        media.Add((name, data));
        string rel = Relation(RelImage, "media/" + name);
        long cx = (long)(widthPt * 12700), cy = (long)(heightPt * 12700);
        string drawing =
            $"<w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent cx=\"{cx}\" cy=\"{cy}\"/><wp:docPr id=\"{n}\" name=\"Picture {n}\" descr=\"{X(alt)}\"/>"
            + "<wp:cNvGraphicFramePr><a:graphicFrameLocks xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" noChangeAspect=\"1\"/></wp:cNvGraphicFramePr>"
            + "<a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">"
            + $"<pic:pic xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:nvPicPr><pic:cNvPr id=\"{n}\" name=\"{name}\" descr=\"{X(alt)}\"/><pic:cNvPicPr/></pic:nvPicPr>"
            + $"<pic:blipFill><a:blip r:embed=\"{rel}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>"
            + $"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr></pic:pic>"
            + "</a:graphicData></a:graphic></wp:inline></w:drawing>";
        // a formula sits on the line's baseline, lowered by how far it reaches below it (in half points)
        string position = descent > 0 ? $"<w:rPr><w:position w:val=\"{-(int)Math.Round(descent * 2)}\"/></w:rPr>" : "";
        return $"<w:r>{position}{drawing}</w:r>";
    }

    // ----- package -----

    private string PageSettings(bool titlePage = false)
    {
        var (w, h) = o.PaperSize();
        int tw = (int)Math.Round(w * 56.6929), th = (int)Math.Round(h * 56.6929), m = (int)Math.Round(o.Margin * 56.6929);
        var sb = new StringBuilder();
        if (!titlePage && o.Header is not null)
        {
            sb.Append("<w:headerReference w:type=\"default\" r:id=\"rIdHeader\"/>");
        }

        if (!titlePage && (o.Footer is not null || o.PageNumbers))
        {
            sb.Append("<w:footerReference w:type=\"default\" r:id=\"rIdFooter\"/>");
        }

        sb.Append(CultureInfo.InvariantCulture, $"<w:pgSz w:w=\"{tw}\" w:h=\"{th}\"{(o.Landscape ? " w:orient=\"landscape\"" : "")}/>");
        sb.Append(CultureInfo.InvariantCulture, $"<w:pgMar w:top=\"{m}\" w:right=\"{m}\" w:bottom=\"{m}\" w:left=\"{m}\" w:header=\"{m / 2}\" w:footer=\"{m / 2}\" w:gutter=\"0\"/>");
        if (!titlePage && o.Columns > 1)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<w:cols w:num=\"{o.Columns}\" w:space=\"567\"/>");
        }

        if (!titlePage && o.Template == "letter" && o.Header is not null)
        {
            sb.Append("<w:titlePg/>");
        }

        return sb.ToString();
    }

    private byte[] Package(Prepared doc)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var s = entry.Open();
                s.Write(Encoding.UTF8.GetBytes(text));
            }

            void AddBytes(string name, byte[] data)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var s = entry.Open();
                s.Write(data);
            }

            bool header = o.Header is not null, footer = o.Footer is not null || o.PageNumbers;
            Add("[Content_Types].xml", Xml.ContentTypes(header, footer));
            Add("_rels/.rels", Xml.RootRels);
            Add("docProps/core.xml", Xml.Core(o.Title, o.Authors, o.Subject));
            Add("docProps/app.xml", Xml.App);
            Add("word/document.xml", Xml.DocumentStart + body + "<w:sectPr>" + PageSettings() + "</w:sectPr></w:body></w:document>");
            Add("word/styles.xml", Xml.Styles(o));
            Add("word/settings.xml", Xml.Settings(o.Lang));
            Add("word/numbering.xml", Xml.Numbering(numberingInstances));
            Add("word/footnotes.xml", Xml.Footnotes(footnotes));
            if (header)
            {
                Add("word/header1.xml", Xml.HeaderFooter("hdr", o.Header!, pageNumber: false, align: "right"));
            }

            if (footer)
            {
                Add("word/footer1.xml", Xml.HeaderFooter("ftr", o.Footer ?? "", o.PageNumbers, align: o.Footer is null ? "center" : "left"));
            }

            Add("word/_rels/document.xml.rels", Xml.DocumentRels(relations, header, footer));
            foreach (var (name, data) in media)
            {
                AddBytes("word/media/" + name, data);
            }
        }

        return stream.ToArray();
    }

    private static string Num(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);

    /// <summary>Text for XML: escaped, and without the control characters XML cannot hold.</summary>
    public static string X(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            switch (c)
            {
                case '&':
                    sb.Append("&amp;");
                    break;
                case '<':
                    sb.Append("&lt;");
                    break;
                case '>':
                    sb.Append("&gt;");
                    break;
                case '"':
                    sb.Append("&quot;");
                    break;
                case < ' ' when c is not ('\t' or '\n' or '\r'):
                    break;
                case '\uFFFE' or '\uFFFF':
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }
}
