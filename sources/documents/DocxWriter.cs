using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document as a Word .docx file (Office Open XML), built here without Word: styles Word users can
/// change, real headings (so Word's navigation and contents work), numbered captions, footnotes, bookmarks for
/// cross-references, booktabs-style tables, equations Word can edit, and pictures as SVG with a PNG copy for
/// older programs. With a reference document, its styles, page and headers are used instead.
/// </summary>
public sealed class DocxWriter
{
    private readonly Prepared doc;
    private readonly Options o;
    private readonly ModelDocument? reference;
    private readonly StringBuilder body = new();
    private readonly List<string> footnotes = [];
    private readonly List<(string Id, string Type, string Target, bool External)> relations = [];
    private readonly List<(string Name, byte[] Data)> media = [];
    private readonly List<(string Chart, byte[] Workbook)> charts = [];
    private readonly SortedDictionary<int, bool> lists = [];
    private int bookmarks;
    private int drawings;

    private DocxWriter(Prepared doc)
    {
        this.doc = doc;
        o = doc.Options;
        reference = o.TemplateFiles.TryGetValue(".docx", out string? file) ? ModelDocument.Read(file) : null;
    }

    public static byte[] Write(Prepared doc)
    {
        var w = new DocxWriter(doc);
        w.Blocks(FlowBuilder.Build(doc, m => Omml.Write(m) is not null, svg: true));
        return w.Package();
    }

    private string Relation(string type, string target, bool external = false)
    {
        string id = "rId" + (relations.Count + 10).ToString(CultureInfo.InvariantCulture);
        relations.Add((id, type, target, external));
        return id;
    }

    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelLink = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";

    // ----- blocks -----

    private void Blocks(IReadOnlyList<Flow> blocks)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case Para p:
                    body.Append(Paragraph(p));
                    break;
                case EquationFlow e:
                    Equation(e);
                    break;
                case TableFlow t:
                    Table(t);

                    // Word needs a paragraph after a table at the end, and between two tables
                    if (i + 1 >= blocks.Count || blocks[i + 1] is TableFlow or EquationFlow)
                    {
                        body.Append(Paragraph(new Para("AfterTable", [])));
                    }

                    break;
                case ContentsFlow c:
                    Contents(c);
                    break;
                case TitlePageEnd:
                    // the title page is a section of its own with no header or footer, centred on the page
                    body.Append("<w:p><w:pPr><w:sectPr>").Append(PageSettings(titlePage: true)).Append("</w:sectPr></w:pPr></w:p>");
                    break;
            }
        }
    }

    private string Paragraph(Para p)
    {
        var sb = new StringBuilder("<w:p><w:pPr><w:pStyle w:val=\"").Append(p.Style).Append("\"/>");
        if (p.KeepNext)
        {
            sb.Append("<w:keepNext/>");
        }

        if (p.List is { Marker: true } l)
        {
            lists[l.List] = l.Ordered;
            sb.Append(CultureInfo.InvariantCulture, $"<w:numPr><w:ilvl w:val=\"{l.Depth}\"/><w:numId w:val=\"{l.List}\"/></w:numPr>");
        }

        if (p.Rule)
        {
            sb.Append("<w:pBdr><w:bottom w:val=\"single\" w:sz=\"12\" w:space=\"1\" w:color=\"" + StyleSheet.Ink + "\"/></w:pBdr>");
        }

        if (p.Tabs.Count > 0)
        {
            sb.Append("<w:tabs>");
            foreach (var (position, align) in p.Tabs)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<w:tab w:val=\"{align}\" w:pos=\"{position}\"/>");
            }

            sb.Append("</w:tabs>");
        }

        if (p.Before is not null || p.After is not null)
        {
            sb.Append("<w:spacing").Append(p.Before is int b ? $" w:before=\"{b}\"" : "").Append(p.After is int a ? $" w:after=\"{a}\"" : "").Append("/>");
        }

        if (p.List is { Marker: false } inside)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<w:ind w:left=\"{Word.ListIndent(inside)}\"/>");
        }

        if (p.Align is not null)
        {
            sb.Append("<w:jc w:val=\"").Append(p.Align).Append("\"/>");
        }

        return sb.Append("</w:pPr>").Append(Runs(p.Runs)).Append(p.PageBreak ? "<w:r><w:br w:type=\"page\"/></w:r>" : "").Append("</w:p>").ToString();
    }

    private void Equation(EquationFlow e)
    {
        string number = e.Number is null ? "" : TextOf(new TextRun(e.Number, TextStyle.Plain));
        int width = FlowBuilder.TextWidth(o);
        if (e.Formula is MathRun math)
        {
            string formula = $"<m:oMathPara>{Omml.Write(math.MathMl)}</m:oMathPara>";
            if (e.Number is null)
            {
                body.Append("<w:p><w:pPr><w:pStyle w:val=\"Equation\"/></w:pPr>").Append(formula).Append("</w:p>");
                return;
            }

            // Word sets a formula as displayed only on a line of its own, so the number stands in a cell beside it
            int side = 900;
            string Cell(int w, string content) => $"<w:tc><w:tcPr><w:tcW w:w=\"{w}\" w:type=\"dxa\"/><w:vAlign w:val=\"center\"/></w:tcPr>{content}</w:tc>";
            body.Append(CultureInfo.InvariantCulture, $"<w:tbl><w:tblPr><w:tblW w:w=\"{width}\" w:type=\"dxa\"/><w:tblLayout w:type=\"fixed\"/></w:tblPr>")
                .Append(CultureInfo.InvariantCulture, $"<w:tblGrid><w:gridCol w:w=\"{side}\"/><w:gridCol w:w=\"{width - 2 * side}\"/><w:gridCol w:w=\"{side}\"/></w:tblGrid><w:tr><w:trPr><w:cantSplit/></w:trPr>")
                .Append(Cell(side, "<w:p><w:pPr><w:pStyle w:val=\"Equation\"/></w:pPr></w:p>"))
                .Append(Cell(width - 2 * side, $"<w:p><w:pPr><w:pStyle w:val=\"Equation\"/></w:pPr>{formula}</w:p>"))
                .Append(Cell(side, $"<w:p><w:pPr><w:pStyle w:val=\"Equation\"/><w:jc w:val=\"right\"/></w:pPr>{(e.Anchor is null ? number : Bookmarked(e.Anchor, number))}</w:p>"))
                .Append("</w:tr></w:tbl>").Append(Paragraph(new Para("AfterTable", [])));
            return;
        }

        body.Append(Paragraph(Word.Line(e, o)));
    }

    private void Contents(ContentsFlow c)
    {
        var paragraphs = Word.Entries(c);
        string? field = Word.ContentsField(c, doc);
        body.Append(Paragraph(paragraphs[0]));
        for (int i = 1; i < paragraphs.Count; i++)
        {
            // a field Word fills in with page numbers when it is updated; until then, the entries as links
            string begin = field is null || i > 1 ? "" : "<w:r><w:fldChar w:fldCharType=\"begin\" w:dirty=\"true\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> "
                + X(field) + " </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>";
            string end = field is null || i < paragraphs.Count - 1 ? "" : "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";
            body.Append("<w:p><w:pPr><w:pStyle w:val=\"").Append(paragraphs[i].Style).Append("\"/></w:pPr>").Append(begin).Append(Runs(paragraphs[i].Runs)).Append(end).Append("</w:p>");
        }
    }

    private void Table(TableFlow t)
    {
        body.Append("<w:tbl><w:tblPr>").Append(t.Plain ? "" : "<w:tblStyle w:val=\"SinewTable\"/>")
            .Append(CultureInfo.InvariantCulture, $"<w:tblW w:w=\"{t.Widths.Sum()}\" w:type=\"dxa\"/>").Append(t.Plain ? "" : "<w:jc w:val=\"center\"/>")
            .Append("<w:tblLayout w:type=\"fixed\"/><w:tblLook w:val=\"04A0\" w:firstRow=\"1\" w:lastRow=\"0\" w:firstColumn=\"0\" w:lastColumn=\"0\" w:noHBand=\"1\" w:noVBand=\"1\"/></w:tblPr><w:tblGrid>");
        foreach (int width in t.Widths)
        {
            body.Append(CultureInfo.InvariantCulture, $"<w:gridCol w:w=\"{width}\"/>");
        }

        body.Append("</w:tblGrid>");
        foreach (var row in t.Rows)
        {
            body.Append("<w:tr><w:trPr><w:cantSplit/>").Append(row.Header ? "<w:tblHeader/>" : "").Append("</w:trPr>");
            int column = 0;
            foreach (var cell in row.Cells)
            {
                body.Append(CultureInfo.InvariantCulture, $"<w:tc><w:tcPr><w:tcW w:w=\"{t.Widths.Skip(column).Take(cell.Span).Sum()}\" w:type=\"dxa\"/>")
                    .Append(cell.Span > 1 ? $"<w:gridSpan w:val=\"{cell.Span}\"/>" : "")
                    .Append("<w:tcBorders>").Append(Border("top", cell.Top)).Append("<w:left w:val=\"nil\"/>").Append(Border("bottom", cell.Bottom)).Append("<w:right w:val=\"nil\"/></w:tcBorders>")
                    .Append(cell.Fill is null ? "" : $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{cell.Fill}\"/>").Append("</w:tcPr>")
                    .Append(string.Concat(cell.Content.Select(Paragraph))).Append("</w:tc>");
                column += cell.Span;
            }

            body.Append("</w:tr>");
        }

        body.Append("</w:tbl>");
    }

    private static string Border(string side, int size)
        => size > 0 ? $"<w:{side} w:val=\"single\" w:sz=\"{size}\" w:space=\"0\" w:color=\"{StyleSheet.Ink}\"/>" : $"<w:{side} w:val=\"nil\"/>";

    // ----- runs -----

    private string Runs(IReadOnlyList<Run> runs)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < runs.Count; i++)
        {
            // the runs of one link stand together inside it
            if (runs[i] is TextRun { Style: { } style } && (style.Url ?? style.Anchor) is not null)
            {
                int end = i;
                while (end < runs.Count && runs[end] is TextRun next && next.Style.Url == style.Url && next.Style.Anchor == style.Anchor)
                {
                    end++;
                }

                sb.Append(style.Url is { } url ? $"<w:hyperlink r:id=\"{Relation(RelLink, url, external: true)}\" w:history=\"1\">" : $"<w:hyperlink w:anchor=\"{X(style.Anchor!)}\" w:history=\"1\">")
                    .Append(string.Concat(runs.Skip(i).Take(end - i).Select(One))).Append("</w:hyperlink>");
                i = end - 1;
            }
            else
            {
                sb.Append(One(runs[i]));
            }
        }

        return sb.ToString();
    }

    private string One(Run run) => run switch
    {
        TextRun t => TextOf(t),
        PictureRun { Chart: { } chart } p => Chart(p, chart),
        PictureRun p => Picture(p),
        MathRun m => Omml.Write(m.MathMl) ?? "",
        BookmarkRun b => Bookmarked(b.Name, Runs(b.Runs)),
        NoteRun n => Footnote(n),
        _ => "",
    };

    private string Bookmarked(string name, string runs)
    {
        int id = ++bookmarks;
        return $"<w:bookmarkStart w:id=\"{id}\" w:name=\"{X(name)}\"/>{runs}<w:bookmarkEnd w:id=\"{id}\"/>";
    }

    private static string TextOf(TextRun run)
    {
        var s = run.Style;
        var sb = new StringBuilder("<w:r>");
        string properties = (s.Url is not null ? "<w:rStyle w:val=\"Hyperlink\"/>" : s.Code ? "<w:rStyle w:val=\"InlineCode\"/>" : "")
            + (s.Bold ? "<w:b/>" : "") + (s.Italic ? "<w:i/>" : "")
            + (s.Color is null ? "" : $"<w:color w:val=\"{s.Color}\"/>")
            + (s.Size is int size ? $"<w:sz w:val=\"{size}\"/>" : "")
            + (s.Super ? "<w:vertAlign w:val=\"superscript\"/>" : "");
        if (properties.Length > 0)
        {
            sb.Append("<w:rPr>").Append(properties).Append("</w:rPr>");
        }

        // tabs and line breaks inside text become Word's own
        int start = 0;
        for (int i = 0; i <= run.Text.Length; i++)
        {
            if (i == run.Text.Length || run.Text[i] is '\t' or '\n')
            {
                if (i > start)
                {
                    sb.Append("<w:t xml:space=\"preserve\">").Append(X(run.Text[start..i])).Append("</w:t>");
                }

                if (i < run.Text.Length)
                {
                    sb.Append(run.Text[i] == '\t' ? "<w:tab/>" : "<w:br/>");
                }

                start = i + 1;
            }
        }

        return sb.Append("</w:r>").ToString();
    }

    private string Footnote(NoteRun note)
    {
        int id = footnotes.Count + 1;
        footnotes.Add(""); // keeps the place, so that the numbers follow the text
        const string Mark = "<w:r><w:rPr><w:rStyle w:val=\"FootnoteReference\"/></w:rPr><w:footnoteRef/></w:r><w:r><w:t xml:space=\"preserve\"> </w:t></w:r>";
        var sb = new StringBuilder($"<w:footnote w:id=\"{id}\">");
        for (int i = 0; i < note.Paragraphs.Count; i++)
        {
            sb.Append("<w:p><w:pPr><w:pStyle w:val=\"FootnoteText\"/></w:pPr>").Append(i == 0 ? Mark : "")
                .Append(string.Concat(note.Paragraphs[i].Runs.Select(InNote))).Append("</w:p>");
        }

        footnotes[id - 1] = sb.Append("</w:footnote>").ToString();
        return $"<w:r><w:rPr><w:rStyle w:val=\"FootnoteReference\"/></w:rPr><w:footnoteReference w:id=\"{id}\"/></w:r>";
    }

    /// <summary>
    /// Footnotes are a part of the file of their own: links and pictures in them would need relations of their
    /// own too, so a link's address follows it and a formula Word cannot write is given as text.
    /// </summary>
    private string InNote(Run run) => run switch
    {
        TextRun { Style.Url: { } url } t => TextOf(t with { Style = t.Style with { Url = null }, Text = t.Text == url ? t.Text : $"{t.Text} ({url})" }),
        TextRun { Style.Anchor: { } anchor } t => $"<w:hyperlink w:anchor=\"{X(anchor)}\" w:history=\"1\">{TextOf(t)}</w:hyperlink>",
        PictureRun p => TextOf(new TextRun(p.Alt, new TextStyle(Italic: true))),
        _ => One(run),
    };

    // ----- pictures -----

    /// <summary>A chart of Word's own, with its data in a workbook that Word opens to edit it.</summary>
    private string Chart(PictureRun p, ChartPlot plot)
    {
        int n = ++drawings;
        charts.Add(WordChart.Write(plot, StyleSheet.BodyFont(o)));
        string rel = Relation(WordChart.Relation, FormattableString.Invariant($"charts/chart{charts.Count}.xml"));
        long cx = (long)(p.Width * 12700), cy = (long)(p.Height * 12700);
        return $"<w:r><w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent cx=\"{cx}\" cy=\"{cy}\"/><wp:docPr id=\"{n}\" name=\"Chart {n}\" descr=\"{X(p.Alt)}\"/>"
            + "<wp:cNvGraphicFramePr/><a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:graphicData uri=\"" + WordChart.Namespace + "\">"
            + $"<c:chart xmlns:c=\"{WordChart.Namespace}\" r:id=\"{rel}\"/></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>";
    }

    private string Picture(PictureRun p)
    {
        int n = ++drawings;
        string name = $"image{n}.{(p.Mime == "image/jpeg" ? "jpeg" : "png")}";
        media.Add((name, p.Data));
        string rel = Relation(RelImage, "media/" + name);
        string svg = "";
        if (p.Svg is { } vector)
        {
            media.Add(($"image{n}.svg", vector));
            svg = "<a:extLst><a:ext uri=\"{96DAC541-7B7A-43D3-8B79-37D633B846F1}\"><asvg:svgBlip xmlns:asvg=\"http://schemas.microsoft.com/office/drawing/2016/SVG/main\" r:embed=\""
                + Relation(RelImage, $"media/image{n}.svg") + "\"/></a:ext></a:extLst>";
        }

        long cx = (long)(p.Width * 12700), cy = (long)(p.Height * 12700);
        string alt = X(p.Alt);
        string drawing =
            $"<w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent cx=\"{cx}\" cy=\"{cy}\"/><wp:docPr id=\"{n}\" name=\"Picture {n}\" descr=\"{alt}\"/>"
            + "<wp:cNvGraphicFramePr><a:graphicFrameLocks xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" noChangeAspect=\"1\"/></wp:cNvGraphicFramePr>"
            + "<a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">"
            + $"<pic:pic xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:nvPicPr><pic:cNvPr id=\"{n}\" name=\"{name}\" descr=\"{alt}\"/><pic:cNvPicPr/></pic:nvPicPr>"
            + $"<pic:blipFill><a:blip r:embed=\"{rel}\">{svg}</a:blip><a:stretch><a:fillRect/></a:stretch></pic:blipFill>"
            + $"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr></pic:pic>"
            + "</a:graphicData></a:graphic></wp:inline></w:drawing>";

        // a formula sits on the line's baseline, lowered by how far it reaches below it (in half points)
        string position = p.Descent > 0 ? $"<w:rPr><w:position w:val=\"{-(int)Math.Round(p.Descent * 2)}\"/></w:rPr>" : "";
        return $"<w:r>{position}{drawing}</w:r>";
    }

    // ----- package -----

    private string PageSettings(bool titlePage = false)
    {
        if (reference?.Section is { } section && !titlePage)
        {
            return section;
        }

        var (w, h) = o.PaperSize();
        int m = Units.Twips(o.Margin);
        var sb = new StringBuilder();
        if (!titlePage && o.Header is not null)
        {
            sb.Append("<w:headerReference w:type=\"default\" r:id=\"rIdHeader\"/>");
        }

        if (!titlePage && HasFooter)
        {
            sb.Append("<w:footerReference w:type=\"default\" r:id=\"rIdFooter\"/>");
        }

        sb.Append(CultureInfo.InvariantCulture, $"<w:pgSz w:w=\"{Units.Twips(w)}\" w:h=\"{Units.Twips(h)}\"{(o.Landscape ? " w:orient=\"landscape\"" : "")}/>");
        sb.Append(CultureInfo.InvariantCulture, $"<w:pgMar w:top=\"{m}\" w:right=\"{m}\" w:bottom=\"{m}\" w:left=\"{m}\" w:header=\"{m / 2}\" w:footer=\"{m / 2}\" w:gutter=\"0\"/>");
        if (!titlePage && o.Columns > 1)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<w:cols w:num=\"{o.Columns}\" w:space=\"{Units.ColumnGap}\"/>");
        }

        return sb.Append(titlePage ? "<w:vAlign w:val=\"center\"/>" : "").Append(!titlePage && o.Template == "letter" && o.Header is not null ? "<w:titlePg/>" : "").ToString();
    }

    private bool HasFooter => o.Footer is not null || o.PageNumbers;

    private byte[] Package()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text) => Zip.Add(zip, name, text);

            bool own = reference?.Section is null;
            bool header = own && o.Header is not null, footer = own && HasFooter;
            string start = Xml.DocumentStart;
            string document = start + body + "<w:sectPr>" + PageSettings() + "</w:sectPr></w:body></w:document>";
            string notes = Xml.Footnotes(footnotes);
            string styles = Xml.Styles(o);
            string headerPart = header ? Xml.HeaderFooter("hdr", o.Header!, pageNumber: false, "right", 0) : "";
            string footerPart = footer ? Xml.HeaderFooter("ftr", o.Footer ?? "", o.PageNumbers, o.Footer is null ? "center" : "left", Units.Twips(o.PaperSize().Width - 2 * o.Margin)) : "";
            if (reference is not null)
            {
                styles = reference.Merge(styles);
                (document, notes, headerPart, footerPart) = (reference.Renamed(document), reference.Renamed(notes), reference.Renamed(headerPart), reference.Renamed(footerPart));
            }

            Add("[Content_Types].xml", Xml.ContentTypes(header, footer, [.. reference?.ContentTypes ?? [], .. ChartTypes()]));
            Add("_rels/.rels", Xml.RootRels);
            Add("docProps/core.xml", Xml.Core(o.Title, o.Authors, o.Subject));
            Add("docProps/app.xml", Xml.App);
            Add("word/document.xml", document);
            Add("word/styles.xml", styles);
            Add("word/settings.xml", Xml.Settings(o.Lang));
            Add("word/numbering.xml", Xml.Numbering(lists));
            Add("word/footnotes.xml", notes);
            if (header)
            {
                Add("word/header1.xml", headerPart);
            }

            if (footer)
            {
                Add("word/footer1.xml", footerPart);
            }

            Add("word/_rels/document.xml.rels", Xml.DocumentRels([.. relations, .. reference?.Relations ?? []], header, footer));
            foreach (var (name, data) in media)
            {
                Zip.Add(zip, "word/media/" + name, data);
            }

            for (int i = 0; i < charts.Count; i++)
            {
                string n = (i + 1).ToString(CultureInfo.InvariantCulture);
                Add($"word/charts/chart{n}.xml", charts[i].Chart);
                Add($"word/charts/_rels/chart{n}.xml.rels", Xml.Relationships("rId1", WordChart.WorkbookRelation, $"../embeddings/chart{n}.xlsx"));
                Zip.Add(zip, $"word/embeddings/chart{n}.xlsx", charts[i].Workbook, stored: true);
            }

            foreach (var (name, data) in reference?.Parts ?? [])
            {
                Zip.Add(zip, name, data);
            }
        }

        return stream.ToArray();
    }

    private IEnumerable<(string Name, string Type)> ChartTypes() => charts.Count == 0 ? []
        : charts.Select((_, i) => (FormattableString.Invariant($"/word/charts/chart{i + 1}.xml"), WordChart.ContentType)).Prepend(("xlsx", WordChart.WorkbookType));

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

/// <summary>Writes the parts of zipped formats with a fixed date, so that the same document gives the same file.</summary>
public static class Zip
{
    public static void Add(ZipArchive zip, string name, string text) => Add(zip, name, Encoding.UTF8.GetBytes(text));

    public static void Add(ZipArchive zip, string name, byte[] data, bool stored = false)
    {
        bool packed = stored || name.EndsWith(".png", StringComparison.Ordinal) || name.EndsWith(".jpeg", StringComparison.Ordinal);
        var entry = zip.CreateEntry(name, packed ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var s = entry.Open();
        s.Write(data);
    }
}
