using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document as one self-contained HTML page: numbered sections, figures, tables and equations,
/// cross-references and citations as links, footnotes, a contents list, maths as MathML and coloured code.
/// The page has a script only when <c>interactive: true</c> asks for tables to sort and search; parts other plugins
/// presented as HTML keep theirs. The same parts, written as XHTML, make an EPUB's chapters.
/// </summary>
public sealed class HtmlWriter
{
    /// <summary>Body text size in points, which formulas drawn as pictures match.</summary>
    private const double MathSize = 12.4;

    private readonly StringBuilder sb = new();
    private readonly Prepared doc;
    private readonly Options o;
    private readonly Words words;
    private readonly Numbers numbers;
    private readonly Typeset typeset;
    private readonly MathPictures drawn;
    private readonly Queue<Action> footnotes = new();
    private readonly Func<byte[], string, string>? save;
    private int notes;
    private int shownNotes;
    private bool referencesPlaced;

    private HtmlWriter(Prepared doc, Func<byte[], string, string>? save = null)
    {
        this.doc = doc;
        this.save = save;
        o = doc.Options;
        words = doc.Words;
        numbers = doc.Numbers;
        typeset = Typeset.Of(doc);
        drawn = MathPictures.Draw([.. MathPictures.In(doc).Where(m => typeset.Math(m.Math, m.Display) is null)], o, "svg", MathSize);
    }

    /// <summary>Whether this is XHTML for an EPUB, whose pictures are files.</summary>
    private bool Xhtml => save is not null;

    /// <summary>The whole page.</summary>
    public static string Write(Prepared doc)
    {
        var w = new HtmlWriter(doc);
        w.Page();
        return w.sb.ToString();
    }

    /// <summary>Blocks as an HTML fragment, without a page around them, as a document part shows in an HTML report.</summary>
    public static string Fragment(IReadOnlyList<DocBlock> blocks)
    {
        var doc = Prepared.Part(blocks);
        var w = new HtmlWriter(doc);
        w.Blocks(doc.Blocks, 2);
        w.Footnotes();
        return w.sb.ToString();
    }

    /// <summary>
    /// The document as the chapters of an EPUB: what stands before the first section, then a chapter for each section
    /// of the first level, then the references. <paramref name="save"/> keeps a picture and gives the name to use.
    /// </summary>
    public static List<(string Title, string Body)> Chapters(Prepared doc, Func<byte[], string, string> save)
    {
        var w = new HtmlWriter(doc, save);
        var chapters = new List<(string, string)>();
        void Close(string title)
        {
            w.Footnotes();
            string text = w.sb.ToString();
            w.sb.Clear();
            if (text.Trim().Length > 0)
            {
                chapters.Add((title, text));
            }
        }

        w.Front();
        foreach (string kind in w.o.Lists)
        {
            w.ListOf(kind);
        }

        string open = w.o.Title ?? "";
        foreach (var block in doc.Blocks)
        {
            if (block is DocSection section)
            {
                Close(open);
                open = section.Title;
            }

            w.Block(block, 2);
        }

        w.Signature();
        Close(open);
        w.References();
        Close(w.words.References);
        w.Sources();
        Close(w.words.Sources);
        return chapters;
    }

    /// <summary>The styles of a page: the plugin's, the document's font and the project's own stylesheet.</summary>
    /// <param name="o">The options.</param>
    /// <param name="font">Makes a font file's address in the styles.</param>
    public static string Styles(Options o, Func<FontFile, string> font)
    {
        var sb = new StringBuilder(Css).Append('\n').Append(MathCss).Append('\n');
        if (o.Font is { } family)
        {
            foreach (var file in o.Fonts.SelectMany(FontFile.In).Where(f => string.Equals(f.Family, family, StringComparison.OrdinalIgnoreCase)))
            {
                sb.Append("@font-face { font-family: ").Append(CssString(family)).Append("; src: url(\"").Append(font(file)).Append("\"); font-weight: ")
                    .Append(file.Bold ? "bold" : "normal").Append("; font-style: ").Append(file.Italic ? "italic" : "normal").Append("; }\n");
            }

            sb.Append("body { font-family: ").Append(CssString(family)).Append(", ").Append(SerifStack).Append("; }\n");
        }

        if (o.Columns > 1)
        {
            sb.Append(CultureInfo.InvariantCulture, $"main {{ max-width: {Num(o.PaperSize().Width - 2 * o.Margin)}mm; }} .body {{ column-count: {o.Columns}; column-gap: 2em; }}\n");
        }

        if (o.TemplateFiles.TryGetValue(".css", out string? css))
        {
            sb.Append(File.ReadAllText(css).Replace("</style", "<\\/style", StringComparison.OrdinalIgnoreCase)).Append('\n');
        }

        return sb.ToString();
    }

    private void Page()
    {
        sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(o.Lang).Append("\">\n<head>\n<meta charset=\"utf-8\">\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append("<meta name=\"generator\" content=\"Sinew documents plugin\">\n");
        foreach (string author in o.Authors)
        {
            sb.Append("<meta name=\"author\" content=\"").Append(Attr(author)).Append("\">\n");
        }

        sb.Append("<title>").Append(Esc(o.Title ?? o.Subject ?? "Document")).Append("</title>\n<style>\n")
            .Append(Styles(o, f => $"data:font/{Path.GetExtension(f.Path).TrimStart('.').ToLowerInvariant()};base64,{Convert.ToBase64String(File.ReadAllBytes(f.Path))}"));
        sb.Append(CultureInfo.InvariantCulture, $"@page {{ size: {Num(o.PaperSize().Width)}mm {Num(o.PaperSize().Height)}mm; margin: {Num(o.Margin)}mm; }}\n");
        sb.Append("</style>\n</head>\n<body class=\"").Append(o.Template).Append(o.Toc && o.SideToc ? " side-toc" : "").Append("\">\n");
        if (o.Header is { } header)
        {
            sb.Append("<header class=\"running\">").Append(Esc(header)).Append("</header>\n");
        }

        if (o.Toc && o.SideToc)
        {
            Contents();
        }

        sb.Append("<main>\n");
        Front();
        if (o.Toc && !o.SideToc)
        {
            Contents();
        }

        foreach (string kind in o.Lists)
        {
            ListOf(kind);
        }

        sb.Append("<div class=\"body\">\n");
        Blocks(doc.Blocks, 2);
        sb.Append("</div>\n");
        Signature();
        Footnotes();
        References();
        Sources();
        sb.Append("</main>\n");
        if (o.Footer is { } footer)
        {
            sb.Append("<footer class=\"running\">").Append(Esc(footer)).Append("</footer>\n");
        }

        if (o.Interactive && Tree.All(doc.Blocks).Any(b => b is DocTable))
        {
            sb.Append("<script>\n").Append(Script.Replace("SEARCH", JsonText(words.Search), StringComparison.Ordinal)).Append("\n</script>\n");
        }

        sb.Append("</body>\n</html>\n");
    }

    /// <summary>What stands above the text in the document's template.</summary>
    private void Front()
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

    private void Signature()
    {
        if (o.Template == "letter" && o.Signature is { } signature)
        {
            sb.Append("<p class=\"signature\">").Append(Lines(signature.Split('\n'))).Append("</p>\n");
        }
    }

    private void References()
    {
        if (referencesPlaced || typeset.References.Count == 0)
        {
            return;
        }

        referencesPlaced = true;
        bool labelled = typeset.References.Any(e => e.Label is not null);
        sb.Append("<section class=\"references\" id=\"references\">\n<h2>").Append(Esc(words.References)).Append("</h2>\n<ol class=\"bib").Append(labelled ? " numeric" : "").Append("\">\n");
        foreach (var entry in typeset.References)
        {
            sb.Append("<li id=\"").Append(ReferenceId(entry.Key)).Append("\">");
            if (entry.Label is { } label)
            {
                sb.Append("<span class=\"bib-label\">").Append(Esc(label)).Append("</span> ");
            }

            Rich(entry.Text);
            sb.Append("</li>\n");
        }

        sb.Append("</ol>\n</section>\n");
    }

    private static string ReferenceId(string key) => "bib-" + new string([.. key.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-')]);

    private void Sources()
    {
        if (doc.Sources.Count == 0)
        {
            return;
        }

        sb.Append("<footer class=\"sources\"><strong>").Append(Esc(words.Sources)).Append("</strong><ul>\n");
        foreach (string source in doc.Sources)
        {
            sb.Append("<li>").Append(Esc(source)).Append("</li>\n");
        }

        sb.Append("</ul></footer>\n");
    }

    private void TitleBlock()
    {
        if (o.Title is null && o.Authors.Count == 0 && o.Abstract is null)
        {
            return;
        }

        sb.Append("<header class=\"title").Append(o.TitlePage ? " title-page" : "").Append("\">\n");
        if (o.Title is { } title)
        {
            sb.Append("<h1>").Append(Esc(title)).Append("</h1>\n");
        }

        if (o.Subtitle is { } subtitle)
        {
            sb.Append("<p class=\"subtitle\">").Append(Esc(subtitle)).Append("</p>\n");
        }

        if (o.Authors.Count > 0)
        {
            sb.Append("<p class=\"authors\">").Append(string.Join("", o.Authors.Select(a => "<span>" + Esc(a) + "</span>"))).Append("</p>\n");
        }

        if (o.Date is { } date)
        {
            sb.Append("<p class=\"date\">").Append(Esc(date)).Append("</p>\n");
        }

        sb.Append("</header>\n");
        if (o.Abstract is not null)
        {
            sb.Append("<section class=\"abstract\"><h2>").Append(Esc(words.Abstract)).Append("</h2>\n<p>");
            Inlines(doc.Abstract);
            sb.Append("</p></section>\n");
        }
    }

    private void Letter()
    {
        sb.Append("<header class=\"letterhead\">\n");
        if (o.From.Count > 0)
        {
            sb.Append("<p class=\"from\">").Append(Lines(o.From)).Append("</p>\n");
        }

        if (o.To.Count > 0)
        {
            sb.Append("<p class=\"to\">").Append(Lines(o.To)).Append("</p>\n");
        }

        if (o.Date is { } date)
        {
            sb.Append("<p class=\"date\">").Append(Esc(date)).Append("</p>\n");
        }

        if ((o.Subject ?? o.Title) is { } subject)
        {
            sb.Append("<p class=\"subject\"><strong>").Append(Esc(subject)).Append("</strong></p>\n");
        }

        sb.Append("</header>\n");
    }

    private void Memo()
    {
        sb.Append("<header class=\"memo\">\n<h1>").Append(Esc(o.Title ?? words.Memo)).Append("</h1>\n<table>\n");
        foreach (var (label, value) in doc.MemoRows())
        {
            sb.Append("<tr><th>").Append(Esc(label)).Append(":</th><td>").Append(Esc(value)).Append("</td></tr>\n");
        }

        sb.Append("</table>\n</header>\n");
    }

    private void Contents()
    {
        sb.Append("<nav class=\"toc\"><h2>").Append(Esc(words.Contents)).Append("</h2>\n");
        ContentsList(doc.Blocks);
        sb.Append("</nav>\n");
    }

    /// <summary>The list of figures, tables or listings.</summary>
    private void ListOf(string kind)
    {
        sb.Append("<nav class=\"toc list-of\"><h2>").Append(Esc(words.ListOf(kind))).Append("</h2>\n");
        var listed = numbers.Listed(doc.Blocks, kind).ToList();
        sb.Append(listed.Count > 0 ? "<ol>\n" : "");
        foreach (var (block, number, caption) in listed)
        {
            sb.Append("<li><a href=\"#").Append(numbers.AnchorOf(block)).Append("\"><span class=\"num\">").Append(Esc(numbers.WordFor(kind))).Append(' ').Append(number).Append("</span> ");
            Inlines(Prepared.WithoutNotes(caption), linked: false);
            sb.Append("</a></li>\n");
        }

        sb.Append(listed.Count > 0 ? "</ol>\n" : "").Append("</nav>\n");
    }

    private void ContentsList(IEnumerable<DocBlock> blocks)
    {
        var sections = blocks.OfType<DocSection>().ToList();
        if (sections.Count == 0)
        {
            return;
        }

        sb.Append("<ol>\n");
        foreach (var s in sections)
        {
            sb.Append("<li><a href=\"#").Append(numbers.AnchorOf(s)).Append("\">");
            if (o.Numbering && numbers.Of(s) is { } n)
            {
                sb.Append("<span class=\"num\">").Append(n).Append("</span> ");
            }

            sb.Append(Esc(s.Title)).Append("</a>");
            ContentsList(s.Blocks);
            sb.Append("</li>\n");
        }

        sb.Append("</ol>\n");
    }

    // ----- blocks -----

    private void Blocks(IEnumerable<DocBlock> blocks, int level)
    {
        foreach (var block in blocks)
        {
            Block(block, level);
        }
    }

    private void Block(DocBlock block, int level)
    {
        switch (block)
        {
            case DocParagraph p:
                sb.Append("<p>");
                Inlines(p.Inlines);
                sb.Append("</p>\n");
                break;
            case DocSection s:
                int h = System.Math.Min(level, 6);
                sb.Append("<section id=\"").Append(numbers.AnchorOf(s)).Append("\">\n<h").Append(h).Append('>');
                if (o.Numbering && numbers.Of(s) is { } n)
                {
                    sb.Append("<span class=\"num\">").Append(n).Append("</span> ");
                }

                sb.Append(Esc(s.Title)).Append("</h").Append(h).Append(">\n");
                Blocks(s.Blocks, level + 1);
                sb.Append("</section>\n");
                break;
            case DocList l:
                sb.Append(l.Ordered ? "<ol>\n" : "<ul>\n");
                foreach (var item in l.Items)
                {
                    sb.Append("<li>");
                    if (item is [DocParagraph only])
                    {
                        Inlines(only.Inlines);
                    }
                    else
                    {
                        Blocks(item, level);
                    }

                    sb.Append("</li>\n");
                }

                sb.Append(l.Ordered ? "</ol>\n" : "</ul>\n");
                break;
            case DocCode c:
                sb.Append("<pre class=\"code\"><code").Append(c.Language is "text" or "" ? "" : $" class=\"language-{Attr(c.Language)}\"").Append('>');
                int lines = 0;
                foreach (var line in typeset.Code(c))
                {
                    sb.Append(lines++ > 0 ? "\n" : "");
                    Rich(line);
                }

                sb.Append("</code></pre>\n");
                break;
            case DocMath m:
                sb.Append("<div class=\"equation\"").Append(m.Label is { } ml ? $" id=\"{Numbers.Anchor(ml)}\"" : "").Append('>');
                Math(m.Math, display: true);
                if (numbers.Of(m) is { } en)
                {
                    sb.Append("<span class=\"eqnum\">(").Append(en).Append(")</span>");
                }

                sb.Append("</div>\n");
                break;
            case DocQuote q:
                sb.Append("<blockquote>\n");
                Blocks(q.Blocks, level);
                sb.Append("</blockquote>\n");
                break;
            case DocImage i:
                sb.Append("<p class=\"picture\">");
                Image(i.Picture);
                sb.Append("</p>\n");
                break;
            case DocFigure f:
                Figure(f);
                break;
            case DocTable t:
                Table(t, numbers.Of(t), t.Title is null ? null : [new DocText(t.Title)], numbers.AnchorOf(t));
                break;
            case DocRaw { Format: "html" } raw when !Xhtml || IsXml(raw.Text):
                sb.Append(raw.Text).Append('\n');
                break;
            case DocRaw raw:
                sb.Append("<p class=\"left-out\">").Append(Esc(Prepared.OnlyIn(raw))).Append("</p>\n");
                break;
            case DocSides sides:
                Sides(sides);
                break;
            case DocListOf list:
                ListOf(list.Kind);
                break;
            case DocReferences:
                References();
                break;
            case DocPageBreak:
                sb.Append("<div class=\"page-break\"></div>\n");
                break;
            case DocContents:
                Contents();
                break;
        }
    }

    /// <summary>EPUB readers take only well-formed XHTML, which HTML written by hand need not be.</summary>
    private static bool IsXml(string text)
    {
        try
        {
            XElement.Parse("<div>" + text + "</div>");
            return true;
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }
    }

    private void Sides(DocSides sides)
    {
        sb.Append("<div class=\"sides\">\n");
        foreach (var part in sides.Rows.SelectMany(r => new[] { r.Left, r.Right }))
        {
            sb.Append("<div>");
            foreach (var line in part)
            {
                sb.Append(line.Kind == "title" ? "<h1>" : line.Kind == "label" ? "<p class=\"label\">" : "<p>").Append(Esc(line.Text)).Append(line.Kind == "title" ? "</h1>" : "</p>");
            }

            sb.Append("</div>\n");
        }

        sb.Append("</div>\n");
    }

    private void Figure(DocFigure f)
    {
        string? number = numbers.Of(f);
        if (f.Body is DocTable table)
        {
            Table(table, number, f.Caption ?? (table.Title is null ? null : [new DocText(table.Title)]), numbers.AnchorOf(f));
            return;
        }

        sb.Append(f.Body is DocCode ? "<figure class=\"listing\"" : "<figure").Append($" id=\"{numbers.AnchorOf(f)}\"").Append(">\n");
        if (f.Body is DocImage image)
        {
            Image(image.Picture);
            sb.Append('\n');
        }
        else
        {
            Block(f.Body, 3);
        }

        sb.Append("<figcaption><span class=\"caption-label\">").Append(Esc(numbers.WordFor(Numbers.KindOf(f)))).Append(' ').Append(number).Append(f.Caption is null ? "" : ":").Append("</span>");
        if (f.Caption is not null)
        {
            sb.Append(' ');
            Inlines(f.Caption);
        }

        sb.Append("</figcaption>\n</figure>\n");
    }

    private void Image(SinewPicture picture)
    {
        string alt = picture.Alt ?? "";
        sb.Append("<img src=\"").Append(Source(picture.Data, picture.Mime)).Append("\" alt=\"").Append(Attr(alt)).Append('"');
        if (picture.Width > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $" width=\"{System.Math.Round(picture.Width)}\"");
        }

        sb.Append("/>");
    }

    /// <summary>Where a picture is: in the page itself, or a file of the EPUB.</summary>
    private string Source(byte[] data, string mime) => save is not null ? save(data, mime) : $"data:{mime};base64,{Convert.ToBase64String(data)}";

    private void Table(DocTable t, string? number, IReadOnlyList<DocInline>? caption, string? anchor)
    {
        sb.Append("<figure class=\"table\"").Append(anchor is not null ? $" id=\"{anchor}\"" : "").Append(">\n");
        if (number is not null || caption is not null)
        {
            sb.Append("<figcaption>");
            if (number is not null)
            {
                sb.Append("<span class=\"caption-label\">").Append(Esc(words.Table)).Append(' ').Append(number).Append(caption is null ? "" : ":").Append("</span> ");
            }

            if (caption is not null)
            {
                Inlines(caption);
            }

            if (t.Subtitle is { } sub)
            {
                sb.Append("<br/><span class=\"subtitle\">").Append(Esc(sub)).Append("</span>");
            }

            sb.Append("</figcaption>\n");
        }

        sb.Append("<table class=\"booktabs\">\n<thead>\n");
        int n = t.Columns.Count;
        foreach (int level in (t.Spanners ?? []).Select(s => s.Level).Distinct().OrderDescending())
        {
            sb.Append("<tr class=\"spanners\">");
            int column = 0;
            foreach (var s in t.Spanners!.Where(s => s.Level == level).OrderBy(s => s.First))
            {
                for (; column < s.First; column++)
                {
                    sb.Append("<th></th>");
                }

                sb.Append("<th class=\"spanner\" colspan=\"").Append(s.Last - s.First + 1).Append("\">").Append(Esc(s.Label)).Append("</th>");
                column = s.Last + 1;
            }

            for (; column < n; column++)
            {
                sb.Append("<th></th>");
            }

            sb.Append("</tr>\n");
        }

        sb.Append("<tr>");
        foreach (var c in t.Columns)
        {
            sb.Append("<th class=\"").Append(c.Align).Append("\">").Append(Esc(c.Label)).Append("</th>");
        }

        sb.Append("</tr>\n</thead>\n<tbody>\n");
        foreach (var row in t.Rows)
        {
            sb.Append("<tr").Append(row.Kind == "body" ? "" : $" class=\"{Attr(row.Kind)}\"").Append('>');
            int column = 0;
            foreach (var cell in row.Cells)
            {
                string align = cell.Style?.Align ?? (column < n ? t.Columns[column].Align : "left");
                var style = new List<string>();
                if (cell.Style?.Background is { } bg && Color(bg))
                {
                    style.Add("background:" + bg);
                }

                if (cell.Style?.Color is { } fg && Color(fg))
                {
                    style.Add("color:" + fg);
                }

                if (cell.Style?.Bold == true)
                {
                    style.Add("font-weight:600");
                }

                if (cell.Style?.Italic == true)
                {
                    style.Add("font-style:italic");
                }

                sb.Append("<td class=\"").Append(align).Append('"');
                if (cell.Span > 1)
                {
                    sb.Append(" colspan=\"").Append(cell.Span).Append('"');
                }

                if (style.Count > 0)
                {
                    sb.Append(" style=\"").Append(string.Join(";", style)).Append('"');
                }

                sb.Append('>');
                if (cell.Style?.Bar is double bar)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"<span class=\"bar\"><span style=\"width:{System.Math.Round(System.Math.Clamp(bar, 0, 1) * 100, 1)}%\"></span></span> ");
                }

                sb.Append(Esc(cell.Text)).Append("</td>");
                column += System.Math.Max(1, cell.Span);
            }

            sb.Append("</tr>\n");
        }

        sb.Append("</tbody>\n</table>\n");
        var notes = (t.Notes ?? []).ToList();
        if (notes.Count > 0 || t.Source is not null)
        {
            sb.Append("<div class=\"table-notes\">");
            foreach (string note in notes)
            {
                sb.Append("<p>").Append(Esc(note)).Append("</p>");
            }

            if (t.Source is { } source)
            {
                sb.Append("<p><em>").Append(Esc(words.Source)).Append(":</em> ").Append(Esc(source)).Append("</p>");
            }

            sb.Append("</div>\n");
        }

        sb.Append("</figure>\n");
    }

    // ----- inlines -----

    private void Inlines(IEnumerable<DocInline> inlines, bool linked = true)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case DocText t:
                    sb.Append(Esc(t.Text));
                    break;
                case DocStrong s:
                    sb.Append("<strong>");
                    Inlines(s.Inlines, linked);
                    sb.Append("</strong>");
                    break;
                case DocEmphasis e:
                    sb.Append("<em>");
                    Inlines(e.Inlines, linked);
                    sb.Append("</em>");
                    break;
                case DocInlineCode c:
                    sb.Append("<code>").Append(Esc(c.Code)).Append("</code>");
                    break;
                case DocLink l when !linked:
                    Inlines(l.Inlines, linked);
                    break;
                case DocLink l:
                    sb.Append("<a href=\"").Append(Attr(l.Url)).Append("\">");
                    Inlines(l.Inlines);
                    sb.Append("</a>");
                    break;
                case DocInlineMath m:
                    Math(m.Math, display: false);
                    break;
                case DocRef r when !linked:
                    sb.Append(Esc(numbers.Labels[r.Label].Text));
                    break;
                case DocRef r:
                    var target = numbers.Labels[r.Label];
                    sb.Append("<a class=\"ref\" href=\"#").Append(target.Anchor).Append("\">").Append(Esc(target.Text)).Append("</a>");
                    break;
                case DocCites c:
                    var (cited, inNote) = typeset.Cite(c);
                    if (inNote)
                    {
                        while (sb.Length > 0 && sb[^1] == ' ')
                        {
                            sb.Length--;
                        }

                        Note(() => Rich(cited));
                    }
                    else
                    {
                        sb.Append("<span class=\"cite\">");
                        Rich(cited, linked);
                        sb.Append("</span>");
                    }

                    break;
                case DocFootnote f:
                    Note(() =>
                    {
                        if (f.Blocks is [DocParagraph only])
                        {
                            Inlines(only.Inlines);
                        }
                        else
                        {
                            Blocks(f.Blocks, 4);
                        }
                    });
                    break;
            }
        }
    }

    /// <summary>A footnote's mark; the note itself is written at the end.</summary>
    private void Note(Action write)
    {
        int n = ++notes;
        footnotes.Enqueue(write);
        sb.Append(CultureInfo.InvariantCulture, $"<sup class=\"fnref\"><a href=\"#fn-{n}\" id=\"fnref-{n}\">{n}</a></sup>");
    }

    private void Math(string math, bool display)
    {
        if (typeset.Math(math, display) is { } native)
        {
            sb.Append((Xhtml ? MathMl.Named(Lined(native)) : Lined(native)).ToString(SaveOptions.DisableFormatting));
        }
        else if (drawn.Of(math, display) is { } picture)
        {
            sb.Append("<img class=\"math").Append(display ? " display" : "").Append("\" src=\"").Append(Source(picture.Data, SinewPicture.Svg))
                .Append("\" alt=\"").Append(Attr(math.Trim())).Append('"')
                .Append(CultureInfo.InvariantCulture, $" style=\"width:{Num(picture.Width / MathSize)}em;height:{Num(picture.Height / MathSize)}em")
                .Append(display ? "" : $";vertical-align:-{Num(picture.Descent / MathSize)}em").Append("\"/>");
        }
        else
        {
            sb.Append("<code class=\"math\">").Append(Esc(math.Trim())).Append("</code>");
        }
    }

    /// <summary>A line over one letter as an accent, and over more as a border, since browsers do not stretch the accent.</summary>
    private static XElement Lined(XElement math)
    {
        var copy = new XElement(math);
        foreach (var over in copy.Descendants("mover").Where(m => m.Elements().ElementAtOrDefault(1) is { Value: "\u0304" }).ToList())
        {
            var term = over.Elements().First();
            if (term.HasElements)
            {
                over.ReplaceWith(new XElement("mrow", new XAttribute("class", "overline"), term));
            }
            else
            {
                over.Elements().Last().Value = "¯";
            }
        }

        return copy;
    }

    /// <summary>Text Typst formatted: a citation, a reference or a line of code.</summary>
    private void Rich(IReadOnlyList<RichText> runs, bool linked = true)
    {
        foreach (var run in runs)
        {
            string? link = !linked ? null : run.Url ?? (run.Key is null ? null : "#" + ReferenceId(run.Key));
            sb.Append(link is null ? "" : $"<a href=\"{Attr(link)}\">")
                .Append(run.Bold ? "<b>" : "").Append(run.Italic ? "<i>" : "").Append(run.Super ? "<sup>" : "")
                .Append(run.Color is null ? "" : $"<span style=\"color:{run.Color}\">").Append(Esc(run.Text)).Append(run.Color is null ? "" : "</span>")
                .Append(run.Super ? "</sup>" : "").Append(run.Italic ? "</i>" : "").Append(run.Bold ? "</b>" : "")
                .Append(link is null ? "" : "</a>");
        }
    }

    private void Footnotes()
    {
        if (footnotes.Count == 0)
        {
            return;
        }

        sb.Append("<section class=\"footnotes\">\n").Append(shownNotes == 0 ? "<ol>" : string.Create(CultureInfo.InvariantCulture, $"<ol start=\"{shownNotes + 1}\">")).Append('\n');

        // a footnote can hold footnotes of its own, which join the end of the list
        while (footnotes.TryDequeue(out var write))
        {
            int n = ++shownNotes;
            sb.Append(CultureInfo.InvariantCulture, $"<li id=\"fn-{n}\">");
            write();
            sb.Append(CultureInfo.InvariantCulture, $" <a class=\"fnback\" href=\"#fnref-{n}\">↩</a></li>\n");
        }

        sb.Append("</ol>\n</section>\n");
    }

    private static string Lines(IEnumerable<string> lines) => string.Join("<br/>", lines.Select(Esc));

    private static bool Color(string color) => color.StartsWith('#') && color.Length is 4 or 7 && color[1..].All(char.IsAsciiHexDigit);

    private static string Esc(string text) => WebUtility.HtmlEncode(string.Concat(text.Where(c => c >= ' ' || c is '\t' or '\n')));

    private static string Attr(string text) => Esc(text);

    private static string JsonText(string text) => "\"" + System.Text.Json.JsonEncodedText.Encode(text) + "\"";

    private static string CssString(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("<", "", StringComparison.Ordinal) + "\"";

    private static string Num(double value) => System.Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);

    private const string SerifStack = "\"Latin Modern Roman\", \"CMU Serif\", \"Iowan Old Style\", \"Palatino Linotype\", Palatino, Georgia, serif";

    private const string Css = """
        :root { color-scheme: light; --ink: #1d1d1f; --muted: #5b5b66; --rule: #1d1d1f; --link: #1f4e9a; --code: #f5f5f7; }
        * { box-sizing: border-box; }
        body { margin: 0; background: #fbfbfa; color: var(--ink); font-family: "Latin Modern Roman", "CMU Serif", "Iowan Old Style", "Palatino Linotype", Palatino, Georgia, serif;
          font-size: 1.0625rem; line-height: 1.6; text-rendering: optimizeLegibility; font-kerning: normal; hyphens: auto; }
        main { max-width: 42rem; margin: 0 auto; padding: 3.5rem 1.5rem 4rem; background: #fff; min-height: 100vh; }
        .body > p, section > p, li > p { text-align: justify; }
        header.title { text-align: center; margin-bottom: 2.5rem; }
        header.title h1 { font-size: 2rem; line-height: 1.2; margin: 0 0 .4rem; font-weight: 700; }
        header.title .subtitle { font-size: 1.25rem; margin: 0 0 .8rem; color: var(--muted); }
        header.title .authors { margin: .6rem 0 .2rem; font-size: 1.1rem; }
        header.title .authors span + span::before { content: ""; display: inline-block; width: 1.8em; }
        header.title .date { margin: 0; color: var(--muted); }
        header.title-page { min-height: 60vh; display: flex; flex-direction: column; justify-content: center; }
        .abstract { margin: 0 auto 2.5rem; max-width: 34rem; font-size: .95rem; }
        .abstract h2 { font-size: 1rem; text-align: center; margin: 0 0 .3rem; }
        h2, h3, h4, h5, h6 { line-height: 1.3; margin: 2rem 0 .7rem; font-weight: 700; break-after: avoid; }
        h2 { font-size: 1.45rem; } h3 { font-size: 1.2rem; } h4 { font-size: 1.05rem; } h5, h6 { font-size: 1rem; font-style: italic; }
        .num { margin-right: .6em; }
        a { color: var(--link); text-decoration: none; } a:hover { text-decoration: underline; }
        nav.toc { margin: 0 0 2.5rem; } nav.toc h2 { margin-top: 0; }
        nav.toc ol { list-style: none; padding-left: 1.4em; margin: .2rem 0; } nav.toc > ol { padding-left: 0; }
        nav.toc a { color: inherit; }
        pre.code { background: var(--code); padding: .8rem 1rem; border-radius: 4px; overflow-x: auto; font-size: .85rem; line-height: 1.45; }
        code { font-family: "JetBrains Mono", "SF Mono", Menlo, Consolas, "DejaVu Sans Mono", monospace; font-size: .88em; }
        p code, li code { background: var(--code); padding: .05em .3em; border-radius: 3px; }
        blockquote { margin: 1.2rem 0; padding: 0 1.2rem; border-left: 3px solid #d0d0d6; color: #3a3a40; }
        figure { margin: 1.8rem 0; text-align: center; break-inside: avoid; }
        figure img, p.picture img { max-width: 100%; height: auto; }
        p.picture { text-align: center; }
        figcaption { font-size: .92rem; margin-top: .6rem; color: #303036; }
        figure.table figcaption { margin: 0 0 .5rem; }
        .caption-label { font-weight: 700; }
        figcaption .subtitle { color: var(--muted); }
        table.booktabs { border-collapse: collapse; margin: 0 auto; font-size: .92rem; line-height: 1.35; font-variant-numeric: tabular-nums; border: 0; }
        table.booktabs thead tr:first-child th { border-top: 1.5px solid var(--rule); }
        table.booktabs thead tr:last-child th { border-bottom: 1px solid var(--rule); }
        table.booktabs tbody tr:last-child td { border-bottom: 1.5px solid var(--rule); }
        table.booktabs th, table.booktabs td { padding: .3rem .75rem; border-left: 0; border-right: 0; }
        table.booktabs th { font-weight: 700; }
        table.booktabs th.spanner { border-bottom: 1px solid var(--rule); font-weight: 600; }
        table.booktabs tr.group td { font-weight: 700; padding-top: .7rem; }
        table.booktabs tr.subtotal td { border-top: 1px solid #b8b8c0; font-weight: 600; }
        table.booktabs tr.total td { border-top: 1px solid var(--rule); font-weight: 700; }
        .left { text-align: left; } .right { text-align: right; } .center { text-align: center; }
        .bar { display: inline-block; width: 4rem; height: .7em; vertical-align: middle; background: transparent; }
        .bar > span { display: block; height: 100%; background: #6aabf1; border-radius: 1px; }
        .table-notes { font-size: .82rem; color: var(--muted); margin-top: .4rem; text-align: left; display: table; margin-left: auto; margin-right: auto; }
        .table-notes p { margin: .1rem 0; }
        .equation { display: flex; align-items: center; justify-content: center; position: relative; margin: 1.2rem 0; }
        .eqnum { position: absolute; right: 0; }
        img.math { display: inline; }
        code.math { background: none; font-style: italic; }
        .fnref { font-size: .72em; line-height: 0; }
        section.footnotes { margin-top: 3rem; border-top: 1px solid #d0d0d6; font-size: .88rem; padding-top: .6rem; }
        section.footnotes ol { padding-left: 1.4em; }
        section.footnotes li > a:not([href^="http"]):not(.fnback) { color: inherit; text-decoration: none; }
        .fnback { margin-left: .3em; }
        section.references { margin-top: 2.5rem; }
        ol.bib { padding-left: 0; list-style: none; font-size: .95rem; }
        ol.bib li { margin: .35rem 0; padding-left: 2.2em; text-indent: -2.2em; }
        ol.bib.numeric li { padding-left: 2.6em; text-indent: -2.6em; }
        .bib-label { display: inline-block; min-width: 2.4em; text-indent: 0; }
        footer.sources { margin-top: 3rem; font-size: .8rem; color: var(--muted); border-top: 1px solid #e3e3e8; padding-top: .6rem; }
        footer.sources ul { margin: .3rem 0 0; padding-left: 1.2em; }
        header.running, footer.running { max-width: 42rem; margin: 0 auto; padding: .6rem 1.5rem; font-size: .8rem; color: var(--muted); }
        header.running { text-align: right; }
        header.letterhead .from { text-align: right; } header.letterhead .date { text-align: right; } header.letterhead { margin-bottom: 1.5rem; }
        p.signature { margin-top: 2.5rem; }
        header.memo h1 { font-size: 1.8rem; margin: 0 0 .6rem; }
        header.memo table { border-collapse: collapse; margin-bottom: .6rem; }
        header.memo th { text-align: left; padding: .15rem 1.2rem .15rem 0; }
        header.memo { border-bottom: 1.5px solid var(--rule); margin-bottom: 1.5rem; padding-bottom: .4rem; }
        .page-break { break-after: page; }
        p.left-out { color: var(--muted); font-style: italic; }
        nav.list-of ol { padding-left: 0; }
        figure.listing { text-align: left; } figure.listing figcaption { text-align: center; } figure.listing pre { margin: 0; }
        .sides { display: grid; grid-template-columns: 1.4fr 1fr; gap: 2rem; margin-bottom: 2rem; }
        .sides h1 { font-size: 1.9rem; line-height: 1.2; margin: 0; } .sides p { margin: 0; text-align: left; } .sides p.label { font-size: .85rem; color: var(--muted); }
        .sides p + p.label { margin-top: .6rem; }
        body.invoice table.booktabs { width: 100%; }
        input.search { display: block; margin: 0 auto .6rem; padding: .35rem .7rem; width: 16rem; max-width: 100%; font: inherit; font-size: .9rem; border: 1px solid #c8c8d0; border-radius: 5px; }
        th[data-sort] { cursor: pointer; user-select: none; } th[data-sort]:hover { color: var(--link); }
        th[aria-sort=ascending]::after { content: " ▲"; font-size: .7em; } th[aria-sort=descending]::after { content: " ▼"; font-size: .7em; }
        @media screen and (min-width: 72rem) {
          body.side-toc { display: grid; grid-template-columns: 17rem minmax(0, 1fr); }
          body.side-toc > * { grid-column: 2; } body.side-toc > main { width: 100%; }
          body.side-toc > nav.toc { grid-column: 1; grid-row: 1 / span 4; position: sticky; top: 0; height: 100vh; overflow-y: auto; margin: 0; padding: 2.5rem 1.2rem; font-size: .88rem; line-height: 1.4; border-right: 1px solid #e3e3e8; }
          body.side-toc > nav.toc h2 { font-size: 1rem; } body.side-toc > nav.toc li { margin: .3rem 0; }
        }
        @media not all and (min-width: 72rem) { body.side-toc > nav.toc { max-width: 42rem; margin: 0 auto; padding: 2.5rem 1.5rem 0; } }
        @media print {
          body { background: #fff; font-size: 11pt; }
          main { max-width: none; padding: 0; min-height: 0; }
          a { color: inherit; }
          header.running, footer.running, input.search { display: none; }
          header.title-page { min-height: 90vh; break-after: page; }
        }
        """;

    /// <summary>What browsers need to set MathML as Typst does.</summary>
    private const string MathCss = """
        math { font-family: "Latin Modern Math", "STIX Two Math", "Cambria Math", math; font-size: 1.05em; }
        .equation > math { max-width: 100%; overflow-x: auto; overflow-y: hidden; }
        mtable.right-align mtd, mtable mtd.right-align, mtable.left-align mtd.right-align, mtable.aligned mtd:nth-child(odd) { justify-items: end; text-align: right; }
        mtable.cases mtd, mtable.left-align mtd, mtable mtd.left-align, mtable.aligned mtd:nth-child(even) { justify-items: start; text-align: left; }
        mtable.cases mtd, mtable.aligned mtd, mtable mtd.flushed, mtable mtd.left-flush { padding-left: 0; }
        mtable.cases mtd, mtable.aligned mtd, mtable mtd.flushed, mtable mtd.right-flush { padding-right: 0; }
        mtable { math-style: inherit; } mtd { math-depth: auto-add; math-style: compact; math-shift: compact; }
        mtable.multiline-equation mtd { math-depth: inherit; math-style: inherit; math-shift: inherit; padding: 0; }
        math > mtable.multiline-equation mtr:not(:last-child) mtd { padding-bottom: .5em; }
        mrow.overline { border-top: .06em solid; padding-top: .12em; }
        mfrac { padding-inline: 0; margin-inline: .1em; }
        """;

    /// <summary>Sorting by a click on a column's name, and a search box over longer tables. No library, nothing from the network.</summary>
    private const string Script = """
        document.querySelectorAll("table.booktabs").forEach(table => {
          const body = table.tBodies[0], head = table.tHead.rows[table.tHead.rows.length - 1];
          const rows = [...body.rows];
          const plain = rows.every(r => r.cells.length === head.cells.length);
          const movable = rows.filter(r => !r.className), fixed = rows.filter(r => r.className);
          if (rows.length > 8) {
            const box = document.createElement("input");
            box.type = "search"; box.className = "search"; box.placeholder = SEARCH; box.setAttribute("aria-label", SEARCH);
            box.addEventListener("input", () => {
              const words = box.value.toLowerCase().split(/\s+/);
              movable.forEach(r => { r.hidden = !words.every(w => r.textContent.toLowerCase().includes(w)); });
            });
            table.before(box);
          }
          if (!plain || fixed.some(r => rows.indexOf(r) < rows.length - fixed.length)) return;
          const number = text => {
            const clean = text.replace(/[\s\u00a0,%]/g, "").replace("\u2212", "-").replace(/[^0-9.eE+-]+$|^[^0-9.+-]+/g, "");
            return clean === "" ? NaN : Number(clean);
          };
          [...head.cells].forEach((cell, i) => {
            cell.dataset.sort = "";
            cell.tabIndex = 0;
            const sort = () => {
              const down = cell.getAttribute("aria-sort") === "ascending";
              [...head.cells].forEach(c => c.removeAttribute("aria-sort"));
              cell.setAttribute("aria-sort", down ? "descending" : "ascending");
              const keyed = movable.map(r => [r.cells[i].textContent.trim(), r]);
              const numeric = keyed.every(([t]) => t === "" || !isNaN(number(t)));
              keyed.sort(([a], [b]) => a === "" ? 1 : b === "" ? -1 : (down ? -1 : 1) * (numeric ? number(a) - number(b) : a.localeCompare(b)));
              body.append(...keyed.map(k => k[1]), ...fixed);
            };
            cell.addEventListener("click", sort);
            cell.addEventListener("keydown", e => { if (e.key === "Enter") sort(); });
          });
        });
        """;
}
