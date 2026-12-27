using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document as an OpenDocument text (.odt), which LibreOffice and Google Docs edit: the same styles as the
/// Word file, headings, lists, notes and bookmarks of the format's own, and formulas as formula objects.
/// </summary>
public sealed class OdtWriter
{
    private const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n";

    private const string Names = " xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\""
        + " xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\""
        + " xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\""
        + " xmlns:svg=\"urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" xmlns:meta=\"urn:oasis:names:tc:opendocument:xmlns:meta:1.0\""
        + " xmlns:dc=\"http://purl.org/dc/elements/1.1/\" office:version=\"1.3\"";

    private readonly Prepared doc;
    private readonly Options o;
    private readonly StringBuilder body = new();
    private readonly StringBuilder automatic = new();
    private readonly Dictionary<string, string> names = new(StringComparer.Ordinal);
    private readonly List<(string Name, string Type, byte[] Data)> files = [];
    private string? nextPage; // the kind of page the next paragraph starts
    private int notes;
    private int frames;
    private int tables;

    private OdtWriter(Prepared doc)
    {
        this.doc = doc;
        o = doc.Options;
    }

    public static byte[] Write(Prepared doc)
    {
        var w = new OdtWriter(doc);
        w.Body(FlowBuilder.Build(doc, _ => true, svg: true));
        return w.Package();
    }

    private static string X(string text) => DocxWriter.X(text);

    private static string Pt(double twips) => (twips / 20).ToString("0.###", CultureInfo.InvariantCulture) + "pt";

    /// <summary>The name of an automatic style, which is made the first time its formatting is asked for.</summary>
    private string Automatic(string family, string attributes, string properties)
    {
        string key = family + attributes + properties;
        if (!names.TryGetValue(key, out string? name))
        {
            name = names[key] = (family switch { "paragraph" => "P", "text" => "T", "graphic" => "G", "table" => "A", "table-column" => "C", "table-cell" => "D", _ => "S" }) + (names.Count + 1).ToString(CultureInfo.InvariantCulture);
            automatic.Append($"<style:style style:name=\"{name}\" style:family=\"{family}\"{attributes}>{properties}</style:style>\n");
        }

        return name;
    }

    // ----- blocks -----

    private void Body(IReadOnlyList<Flow> flow)
    {
        if (flow.Any(f => f is TitlePageEnd))
        {
            nextPage = "TitlePage";
        }

        for (int i = 0; i < flow.Count; i++)
        {
            if (nextPage == "Standard" && flow[i] is not (Para or ContentsFlow))
            {
                body.Append(Paragraph(new Para("AfterTable", [])));
            }

            switch (flow[i])
            {
                case Para { List: not null } first:
                    int end = i;
                    while (end < flow.Count && flow[end] is Para { List: not null })
                    {
                        end++;
                    }

                    var items = flow.Skip(i).Take(end - i).Cast<Para>().ToList();
                    int at = 0;
                    while (at < items.Count)
                    {
                        List(items, ref at, 0);
                    }

                    i = end - 1;
                    break;
                case Para p:
                    body.Append(Paragraph(p));
                    break;
                case EquationFlow e:
                    body.Append(Paragraph(Word.Line(e, o)));
                    break;
                case TableFlow t:
                    Table(t);
                    break;
                case ContentsFlow c:
                    Contents(c);
                    break;
                case TitlePageEnd:
                    nextPage = "Standard";
                    break;
            }
        }
    }

    private void List(List<Para> items, ref int at, int depth)
    {
        int list = items[at].List!.List;
        bool ordered = items[at].List!.Ordered;
        body.Append($"<text:list text:style-name=\"{(ordered ? "Numbers" : "Bullets")}\">\n");
        bool first = true;
        while (at < items.Count && items[at].List!.Depth >= depth && (items[at].List!.Depth > depth || items[at].List!.List == list))
        {
            var place = items[at].List!;
            string tag = place.Depth == depth && place.Marker ? "list-item" : "list-header";
            body.Append($"<text:{tag}{(first && tag == "list-item" && ordered ? $" text:start-value=\"{place.Number}\"" : "")}>");
            first = false;
            if (tag == "list-item")
            {
                body.Append(Paragraph(items[at++] with { List = null }));
            }

            // what follows until the next bullet belongs to this item
            while (at < items.Count && (items[at].List!.Depth > depth || (items[at].List!.Depth == depth && items[at].List!.List == list && !items[at].List!.Marker)))
            {
                if (items[at].List!.Depth > depth)
                {
                    List(items, ref at, depth + 1);
                }
                else
                {
                    body.Append(Paragraph(items[at++] with { List = null }));
                }
            }

            body.Append($"</text:{tag}>\n");
        }

        body.Append("</text:list>\n");
    }

    private string Paragraph(Para p)
    {
        int? heading = p.Style.StartsWith("Heading", StringComparison.Ordinal) ? p.Style[^1] - '0' : null;
        string style = Name(p.Style);
        string properties = (p.Align is { } align ? $" fo:text-align=\"{Align(align)}\"" : "") + (p.Before is int before ? $" fo:margin-top=\"{Pt(before)}\"" : "")
            + (p.After is int after ? $" fo:margin-bottom=\"{Pt(after)}\"" : "") + (p.KeepNext ? " fo:keep-with-next=\"always\"" : "") + (p.PageBreak ? " fo:break-after=\"page\"" : "")
            + (p.Rule ? $" fo:border-bottom=\"1.5pt solid #{StyleSheet.Ink}\" fo:padding-bottom=\"1pt\"" : "");
        string tabs = Tabs(p.Tabs);
        string page = nextPage is null ? "" : $" style:master-page-name=\"{nextPage}\"";
        if (nextPage == "TitlePage")
        {
            // the format cannot centre a page's text between its top and bottom, so it starts a third of the way down
            properties += $" fo:margin-top=\"{Pt(Units.Twips(o.PaperSize().Height) * 0.28)}\"";
        }

        nextPage = null;
        if (properties.Length + tabs.Length + page.Length > 0)
        {
            style = Automatic("paragraph", $" style:parent-style-name=\"{style}\"{page}", $"<style:paragraph-properties{properties}>{tabs}</style:paragraph-properties>");
        }

        string tag = heading is null ? "p" : "h";
        return $"<text:{tag} text:style-name=\"{style}\"{(heading is null ? "" : $" text:outline-level=\"{heading}\"")}>{Runs(p.Runs)}</text:{tag}>\n";
    }

    private static string Tabs(IReadOnlyList<(int Position, string Align)> tabs) => tabs.Count == 0 ? ""
        : $"<style:tab-stops>{string.Concat(tabs.Select(t => $"<style:tab-stop style:position=\"{Pt(t.Position)}\"{(t.Align == "left" ? "" : $" style:type=\"{t.Align}\"")}/>"))}</style:tab-stops>";

    private static string Align(string align) => align switch { "left" => "start", "right" => "end", "both" => "justify", _ => align };

    private static string Name(string style) => style == "Normal" ? "Standard" : style;

    private void Contents(ContentsFlow c)
    {
        var paragraphs = Word.Entries(c);
        if (c.Kind != "sections")
        {
            paragraphs.ForEach(p => body.Append(Paragraph(p)));
            return;
        }

        body.Append("<text:table-of-content text:name=\"Contents\"><text:table-of-content-source text:outline-level=\"3\" text:use-index-marks=\"false\"><text:index-title-template text:style-name=\"TOCHeading\">")
            .Append(X(c.Title)).Append("</text:index-title-template>");
        for (int level = 1; level <= 3; level++)
        {
            body.Append($"<text:table-of-content-entry-template text:outline-level=\"{level}\" text:style-name=\"TOC{level}\"><text:index-entry-link-start/><text:index-entry-text/>"
                + "<text:index-entry-tab-stop style:type=\"right\" style:leader-char=\".\"/><text:index-entry-page-number/><text:index-entry-link-end/></text:table-of-content-entry-template>");
        }

        body.Append("</text:table-of-content-source><text:index-body>\n<text:index-title text:name=\"Contents_Head\">").Append(Paragraph(paragraphs[0])).Append("</text:index-title>\n");
        foreach (var entry in paragraphs.Skip(1))
        {
            body.Append(Paragraph(entry));
        }

        body.Append("</text:index-body></text:table-of-content>\n");
    }

    private void Table(TableFlow t)
    {
        string style = Automatic("table", "", $"<style:table-properties style:width=\"{Pt(t.Widths.Sum())}\" table:align=\"{(t.Plain ? "left" : "center")}\" style:may-break-between-rows=\"true\"/>");
        body.Append(CultureInfo.InvariantCulture, $"<table:table table:name=\"Table{++tables}\" table:style-name=\"{style}\">");
        foreach (int width in t.Widths)
        {
            body.Append($"<table:table-column table:style-name=\"{Automatic("table-column", "", $"<style:table-column-properties style:column-width=\"{Pt(width)}\"/>")}\"/>");
        }

        int headers = t.Rows.TakeWhile(r => r.Header).Count();
        for (int r = 0; r < t.Rows.Count; r++)
        {
            body.Append(r == 0 && headers > 0 ? "<table:table-header-rows>" : "").Append("<table:table-row>");
            foreach (var cell in t.Rows[r].Cells)
            {
                string side = $" fo:padding-left=\"{(t.Plain ? "0pt" : "5.65pt")}\" fo:padding-right=\"5.65pt\" fo:padding-top=\"0pt\" fo:padding-bottom=\"0pt\" fo:border-left=\"none\" fo:border-right=\"none\"";
                string Border(int size) => size == 0 ? "none" : $"{(size / 8.0).ToString("0.##", CultureInfo.InvariantCulture)}pt solid #{StyleSheet.Ink}";
                string cellStyle = Automatic("table-cell", "", $"<style:table-cell-properties{side} fo:border-top=\"{Border(cell.Top)}\" fo:border-bottom=\"{Border(cell.Bottom)}\"{(cell.Fill is { } fill ? $" fo:background-color=\"#{fill}\"" : "")}/>");
                body.Append($"<table:table-cell table:style-name=\"{cellStyle}\" office:value-type=\"string\"{(cell.Span > 1 ? $" table:number-columns-spanned=\"{cell.Span}\"" : "")}>")
                    .Append(string.Concat(cell.Content.Select(Paragraph))).Append("</table:table-cell>").Append(string.Concat(Enumerable.Repeat("<table:covered-table-cell/>", cell.Span - 1)));
            }

            body.Append("</table:table-row>").Append(r == headers - 1 ? "</table:table-header-rows>" : "").Append('\n');
        }

        body.Append("</table:table>\n");
    }

    // ----- runs -----

    private string Runs(IEnumerable<Run> runs) => string.Concat(runs.Select(One));

    private string One(Run run)
    {
        switch (run)
        {
            case TextRun t:
                var s = t.Style;
                string properties = (s.Bold ? " fo:font-weight=\"bold\"" : "") + (s.Italic ? " fo:font-style=\"italic\"" : "") + (s.Color is null ? "" : $" fo:color=\"#{s.Color}\"")
                    + (s.Size is int size ? $" fo:font-size=\"{(size / 2.0).ToString(CultureInfo.InvariantCulture)}pt\"" : "") + (s.Super ? " style:text-position=\"super 60%\"" : "");
                string text = Text(t.Text);
                if (properties.Length > 0 || s.Code)
                {
                    string style = properties.Length == 0 ? "InlineCode" : Automatic("text", s.Code ? " style:parent-style-name=\"InlineCode\"" : "", $"<style:text-properties{properties}/>");
                    text = $"<text:span text:style-name=\"{style}\">{text}</text:span>";
                }

                // without a style of its own, a link would look like the program's links, blue and underlined
                return (s.Url ?? s.Anchor) is null ? text
                    : $"<text:a xlink:type=\"simple\" xlink:href=\"{(s.Url is { } url ? X(url) : "#" + s.Anchor)}\" text:style-name=\"{(s.Url is null ? "Inside" : "Hyperlink")}\" text:visited-style-name=\"{(s.Url is null ? "Inside" : "Hyperlink")}\">{text}</text:a>";
            case BookmarkRun b:
                return $"<text:bookmark-start text:name=\"{b.Name}\"/>{Runs(b.Runs)}<text:bookmark-end text:name=\"{b.Name}\"/>";
            case NoteRun n:
                int number = ++notes;
                return $"<text:note text:id=\"ftn{number}\" text:note-class=\"footnote\"><text:note-citation>{number}</text:note-citation><text:note-body>{string.Concat(n.Paragraphs.Select((p, i) => Paragraph(i > 0 ? p : p with { Runs = [new TextRun(" ", TextStyle.Plain), .. p.Runs] })))}</text:note-body></text:note>";
            case PictureRun p:
                return Picture(p);
            case MathRun m:
                return Formula(m);
            default:
                return "";
        }
    }

    /// <summary>Text with its tabs, line breaks and repeated spaces as the format's elements.</summary>
    private static string Text(string text)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            int spaces = 0;
            while (i + spaces < text.Length && text[i + spaces] == ' ')
            {
                spaces++;
            }

            if (spaces > 1 || (spaces == 1 && i == 0))
            {
                sb.Append(CultureInfo.InvariantCulture, $"<text:s text:c=\"{spaces}\"/>");
                i += spaces - 1;
                continue;
            }

            sb.Append(text[i] switch { '\t' => "<text:tab/>", '\n' => "<text:line-break/>", var c when char.IsSurrogate(c) => c.ToString(), var c => X(c.ToString()) });
        }

        return sb.ToString();
    }

    private string Picture(PictureRun p)
    {
        int n = ++frames;
        string images = "";
        void Add(byte[] data, string extension, string type)
        {
            string name = $"Pictures/image{n}.{extension}";
            files.Add((name, type, data));
            images += $"<draw:image xlink:href=\"{name}\" xlink:type=\"simple\" xlink:show=\"embed\" xlink:actuate=\"onLoad\" draw:mime-type=\"{type}\"/>";
        }

        // a program shows the first it can
        if (p.Svg is { } svg)
        {
            Add(svg, "svg", "image/svg+xml");
        }

        Add(p.Data, p.Mime == "image/jpeg" ? "jpg" : "png", p.Mime);
        return $"<draw:frame draw:style-name=\"{Graphic()}\" draw:name=\"Picture{n}\" text:anchor-type=\"as-char\" svg:y=\"{Pt(-(p.Height - p.Descent) * 20)}\" svg:width=\"{Pt(p.Width * 20)}\" svg:height=\"{Pt(p.Height * 20)}\">{images}<svg:desc>{X(p.Alt)}</svg:desc></draw:frame>";
    }

    private string Graphic() => Automatic("graphic", "", "<style:graphic-properties style:vertical-pos=\"from-top\" style:vertical-rel=\"baseline\" fo:margin=\"0pt\" fo:padding=\"0pt\" fo:border=\"none\"/>");

    private string Formula(MathRun m)
    {
        int n = ++frames;
        var math = new XElement(m.MathMl);
        foreach (var token in math.Descendants().Where(e => !e.HasElements && e.Value.Length > 0).ToList())
        {
            // letters by their style, as formula editors have them, rather than Unicode's mathematical letters
            var parts = MathMl.Split(token.Value);
            token.Value = string.Concat(parts.Select(p => p.Text));
            if (token.Name.LocalName == "mi" && parts.Count == 1)
            {
                string variant = VariantOf(parts[0].Style);
                bool usual = parts[0].Text.Length == 1 ? variant == "italic" : variant == "normal";
                token.SetAttributeValue("mathvariant", usual ? null : variant);
            }
        }

        XNamespace ns = MathMl.Namespace;
        var named = MathMl.Named(math);
        var content = new XElement(ns + "math", named.Attributes(), new XElement(ns + "semantics", new XElement(ns + "mrow", named.Nodes()), 
            StarMath.Write(m.MathMl) is { } editor ? new XElement(ns + "annotation", new XAttribute("encoding", "StarMath 5.0"), editor) : new XElement(ns + "annotation", new XAttribute("encoding", "typst"), m.Source)));
        files.Add(($"Object {n}/content.xml", "text/xml", Encoding.UTF8.GetBytes(Head + content.ToString(SaveOptions.DisableFormatting))));
        files.Add(($"Object {n}/", "application/vnd.oasis.opendocument.formula", []));
        string style = Automatic("graphic", "", "<style:graphic-properties style:vertical-pos=\"middle\" style:vertical-rel=\"text\" fo:margin=\"0pt\" fo:padding=\"0pt\" fo:border=\"none\"/>");
        return $"<draw:frame draw:style-name=\"{style}\" draw:name=\"Formula{n}\" text:anchor-type=\"as-char\"><draw:object xlink:href=\"./Object {n}\" xlink:type=\"simple\" xlink:show=\"embed\" xlink:actuate=\"onLoad\"/><svg:desc>{X(m.Source)}</svg:desc></draw:frame>";
    }

    private static string VariantOf(MathMl.Letters style) => style switch
    {
        MathMl.Letters.Plain => "normal", MathMl.Letters.Bold => "bold", MathMl.Letters.Italic => "italic", MathMl.Letters.Bold | MathMl.Letters.Italic => "bold-italic",
        MathMl.Letters.Double => "double-struck", MathMl.Letters.Mono => "monospace", _ when style.HasFlag(MathMl.Letters.Script) => "script",
        _ when style.HasFlag(MathMl.Letters.Fraktur) => "fraktur", _ => "sans-serif",
    };

    // ----- the file -----

    private byte[] Package()
    {
        string content = Head + $"<office:document-content{Names}>{Fonts()}<office:automatic-styles>\n{automatic}</office:automatic-styles>\n<office:body><office:text>\n{body}</office:text></office:body></office:document-content>";
        string meta = Head + $"<office:document-meta{Names}><office:meta><meta:generator>Sinew documents plugin</meta:generator>{(o.Title is { } title ? $"<dc:title>{X(title)}</dc:title>" : "")}"
            + $"{(o.Subject is { } subject ? $"<dc:subject>{X(subject)}</dc:subject>" : "")}{(o.Authors.Count > 0 ? $"<dc:creator>{X(string.Join(", ", o.Authors))}</dc:creator>" : "")}<dc:language>{Xml.Lang(o.Lang)}</dc:language></office:meta></office:document-meta>";
        const string Type = "application/vnd.oasis.opendocument.text";
        var manifest = new StringBuilder(Head + "<manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"1.3\">\n");
        void List(string name, string type) => manifest.Append($"<manifest:file-entry manifest:full-path=\"{name}\" manifest:media-type=\"{type}\"/>\n");
        List("/", Type);
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Zip.Add(zip, "mimetype", Encoding.ASCII.GetBytes(Type), stored: true);
            foreach (var (name, text) in new[] { ("content.xml", content), ("styles.xml", Styles()), ("meta.xml", meta) })
            {
                Zip.Add(zip, name, text);
                List(name, "text/xml");
            }

            foreach (var (name, type, data) in files)
            {
                List(name, type);
                if (!name.EndsWith('/'))
                {
                    Zip.Add(zip, name, data);
                }
            }

            Zip.Add(zip, "META-INF/manifest.xml", manifest.Append("</manifest:manifest>").ToString());
        }

        return stream.ToArray();
    }

    private string Fonts() => $"<office:font-face-decls><style:font-face style:name=\"Body\" svg:font-family=\"'{X(StyleSheet.BodyFont(o))}'\" style:font-family-generic=\"roman\"/>"
        + $"<style:font-face style:name=\"Mono\" svg:font-family=\"{StyleSheet.CodeFont}\" style:font-family-generic=\"modern\" style:font-pitch=\"fixed\"/></office:font-face-decls>\n";

    private string Styles()
    {
        var sb = new StringBuilder(Head + $"<office:document-styles{Names}>{Fonts()}<office:styles>\n");
        string[] language = Xml.Lang(o.Lang).Split('-');
        foreach (var s in StyleSheet.For(o))
        {
            sb.Append($"<style:style style:name=\"{Name(s.Id)}\" style:display-name=\"{(s.Id == "Normal" ? "Standard" : char.ToUpperInvariant(s.Name[0]) + s.Name[1..])}\" style:family=\"{(s.Character ? "text" : "paragraph")}\"")
                .Append(s.BasedOn is { } based ? $" style:parent-style-name=\"{Name(based)}\"" : "").Append(s.Next is { } next ? $" style:next-style-name=\"{Name(next)}\"" : "")
                .Append(s.Outline is int level ? $" style:default-outline-level=\"{level + 1}\"" : "").Append('>');
            if (!s.Character)
            {
                sb.Append("<style:paragraph-properties").Append(s.Align is { } align ? $" fo:text-align=\"{Align(align)}\"" : "")
                    .Append(s.Before is int before ? $" fo:margin-top=\"{Pt(before)}\"" : "").Append(s.After is int after ? $" fo:margin-bottom=\"{Pt(after)}\"" : "")
                    .Append(s.Left is int left ? $" fo:margin-left=\"{Pt(left)}\"" : "").Append(s.Right is int right ? $" fo:margin-right=\"{Pt(right)}\"" : "")
                    .Append(s.Hanging is int hanging ? $" fo:text-indent=\"{Pt(-hanging)}\"" : "")
                    .Append(s.Line is int line ? $" fo:line-height=\"{(s.LineExact ? Pt(line) : (line * 100 / 240).ToString(CultureInfo.InvariantCulture) + "%")}\"" : "")
                    .Append(s.KeepNext ? " fo:keep-with-next=\"always\"" : "").Append(s.PageBreakBefore ? " fo:break-before=\"page\"" : "")
                    .Append(s.Fill is { } fill ? $" fo:background-color=\"#{fill}\"" : "")
                    .Append(s.RuleLeft is { } leftRule ? $" fo:border-left=\"2.25pt solid #{leftRule}\" fo:padding-left=\"8pt\"" : "").Append(s.RuleTop is { } top ? $" fo:border-top=\"0.5pt solid #{top}\" fo:padding-top=\"4pt\"" : "")
                    .Append(s.Id == "Normal" ? " fo:widows=\"2\" fo:orphans=\"2\"" : "").Append('>')
                    .Append(s.Tab is int tab ? Tabs([(0, "left")]).Replace("0pt", Pt(tab - (s.Hanging ?? 0)), StringComparison.Ordinal) : "")
                    .Append(s.Id.StartsWith("TOC", StringComparison.Ordinal) && char.IsDigit(s.Id[^1]) ? $"<style:tab-stops><style:tab-stop style:position=\"{Pt(FlowBuilder.TextWidth(o) - (s.Left ?? 0))}\" style:type=\"right\" style:leader-style=\"dotted\" style:leader-text=\".\"/></style:tab-stops>" : "")
                    .Append("</style:paragraph-properties>");
            }

            sb.Append("<style:text-properties").Append(s.Mono || s.Id == "Normal" ? $" style:font-name=\"{(s.Mono ? "Mono" : "Body")}\"" : "")
                .Append(s.Size is int size ? $" fo:font-size=\"{(size / 2.0).ToString(CultureInfo.InvariantCulture)}pt\"" : "").Append(s.Bold ? " fo:font-weight=\"bold\"" : "").Append(s.Italic ? " fo:font-style=\"italic\"" : "")
                .Append(s.Color is { } color ? $" fo:color=\"#{color}\"" : "").Append(s.Character && s.Fill is { } behind ? $" fo:background-color=\"#{behind}\"" : "")
                .Append(s.Super ? " style:text-position=\"super 60%\"" : "").Append(s.Id == "Normal" ? $" fo:language=\"{language[0]}\"{(language.Length > 1 ? $" fo:country=\"{language[1]}\"" : "")} fo:hyphenate=\"false\"" : "")
                .Append("/></style:style>\n");
        }

        // links inside the document read as text, as in the PDF
        sb.Append("<style:style style:name=\"Inside\" style:display-name=\"Reference\" style:family=\"text\"/>\n");
        foreach (bool ordered in new[] { false, true })
        {
            sb.Append($"<text:list-style style:name=\"{(ordered ? "Numbers" : "Bullets")}\">");
            for (int depth = 0; depth < 9; depth++)
            {
                int left = Word.ListIndent(new ListPlace(0, ordered, depth, 1)), hanging = ordered ? 400 : 360;
                sb.Append(ordered ? $"<text:list-level-style-number text:level=\"{depth + 1}\" style:num-format=\"1\" style:num-suffix=\".\">" : $"<text:list-level-style-bullet text:level=\"{depth + 1}\" text:bullet-char=\"{Word.Bullet(depth)}\">")
                    .Append($"<style:list-level-properties text:list-level-position-and-space-mode=\"label-alignment\"><style:list-level-label-alignment text:label-followed-by=\"listtab\" text:list-tab-stop-position=\"{Pt(left)}\" fo:text-indent=\"{Pt(-hanging)}\" fo:margin-left=\"{Pt(left)}\"/></style:list-level-properties>")
                    .Append(ordered ? "</text:list-level-style-number>" : "</text:list-level-style-bullet>");
            }

            sb.Append("</text:list-style>\n");
        }

        var (w, h) = o.PaperSize();
        int margin = Units.Twips(o.Margin), width = Units.Twips(w) - 2 * margin;
        string size2 = $"fo:page-width=\"{Pt(Units.Twips(w))}\" fo:page-height=\"{Pt(Units.Twips(h))}\" style:print-orientation=\"{(o.Landscape ? "landscape" : "portrait")}\" fo:margin-left=\"{Pt(margin)}\" fo:margin-right=\"{Pt(margin)}\"";
        string Part(string tag, bool present) => present ? $"<style:{tag}-style><style:header-footer-properties fo:min-height=\"{Pt(margin / 2)}\" fo:margin-{(tag == "header" ? "bottom" : "top")}=\"6pt\" style:dynamic-spacing=\"true\"/></style:{tag}-style>" : "";
        bool header = o.Header is not null, footer = o.Footer is not null || o.PageNumbers, both = o.Footer is not null && o.PageNumbers;
        sb.Append("</office:styles>\n<office:automatic-styles>")
            .Append($"<style:page-layout style:name=\"Page\"><style:page-layout-properties {size2} fo:margin-top=\"{Pt(header ? margin / 2 : margin)}\" fo:margin-bottom=\"{Pt(footer ? margin / 2 : margin)}\">")
            .Append(o.Columns > 1 ? $"<style:columns fo:column-count=\"{o.Columns}\" fo:column-gap=\"{Pt(Units.ColumnGap)}\"/>" : "").Append("</style:page-layout-properties>").Append(Part("header", header)).Append(Part("footer", footer)).Append("</style:page-layout>")
            .Append($"<style:page-layout style:name=\"Title\"><style:page-layout-properties {size2} fo:margin-top=\"{Pt(margin)}\" fo:margin-bottom=\"{Pt(margin)}\"/></style:page-layout>")
            .Append($"<style:style style:name=\"FooterBoth\" style:family=\"paragraph\" style:parent-style-name=\"Footer\"><style:paragraph-properties fo:text-align=\"start\">{Tabs([(width, "right")])}</style:paragraph-properties></style:style>")
            .Append("</office:automatic-styles>\n<office:master-styles><style:master-page style:name=\"Standard\" style:page-layout-name=\"Page\">");
        if (header)
        {
            sb.Append($"<style:header><text:p text:style-name=\"Header\">{Text(o.Header!)}</text:p></style:header>").Append(o.Template == "letter" ? "<style:header-first/>" : "");
        }

        if (footer)
        {
            string text = $"<text:p text:style-name=\"{(both ? "FooterBoth" : "Footer")}\">{Text(o.Footer ?? "")}{(both ? "<text:tab/>" : "")}{(o.PageNumbers ? "<text:page-number text:select-page=\"current\">1</text:page-number>" : "")}</text:p>";
            sb.Append($"<style:footer>{text}</style:footer>");
        }

        return sb.Append("</style:master-page><style:master-page style:name=\"TitlePage\" style:display-name=\"Title Page\" style:page-layout-name=\"Title\"/></office:master-styles></office:document-styles>").ToString();
    }
}
