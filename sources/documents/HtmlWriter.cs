using System.Globalization;
using System.Net;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document as one self-contained HTML page: numbered sections, figures, tables and equations,
/// cross-references and citations as links, footnotes, a contents list, and maths drawn by Typst as SVG.
/// The page has no script of its own; parts other plugins presented as HTML keep theirs.
/// </summary>
public sealed class HtmlWriter
{
    /// <summary>Body text size in points, which maths is drawn at.</summary>
    private const double MathSize = 12.4;

    private readonly StringBuilder sb = new();
    private readonly Options o;
    private readonly Words words;
    private readonly Numbers numbers;
    private readonly Bibliography? bibliography;
    private readonly MathPictures maths;
    private readonly List<IReadOnlyList<DocBlock>> footnotes = [];
    private readonly bool numberSections;

    private HtmlWriter(IReadOnlyList<DocBlock> blocks, Options options, Bibliography? bibliography)
    {
        o = options;
        words = Words.For(o.Lang);
        numberSections = o.Numbering;
        numbers = new Numbers(blocks, numberSections, words);
        this.bibliography = bibliography;
        maths = MathPictures.Draw(blocks, o, "svg", MathSize);
    }

    /// <summary>The whole page.</summary>
    public static string Write(Prepared doc)
    {
        var w = new HtmlWriter(doc.Blocks, doc.Options, doc.Bibliography);
        w.Page(doc);
        return w.sb.ToString();
    }

    /// <summary>Blocks as an HTML fragment, without a page around them, as a document part shows in an HTML report.</summary>
    public static string Fragment(IReadOnlyList<DocBlock> blocks)
    {
        var options = Options.Read(new Dictionary<string, object?>(), new SinewDocument("", []), "part.html");
        var w = new HtmlWriter(Markup.Normalize(blocks), options, null);
        w.Blocks(Markup.Normalize(blocks), 2);
        w.Footnotes();
        return w.sb.ToString();
    }

    private void Page(Prepared doc)
    {
        var (paperW, _) = o.PaperSize();
        sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(o.Lang).Append("\">\n<head>\n<meta charset=\"utf-8\">\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append("<meta name=\"generator\" content=\"Sinew documents plugin\">\n");
        foreach (string author in o.Authors)
        {
            sb.Append("<meta name=\"author\" content=\"").Append(Attr(author)).Append("\">\n");
        }

        sb.Append("<title>").Append(Esc(o.Title ?? o.Subject ?? "Document")).Append("</title>\n<style>\n").Append(Css).Append("\n");
        if (o.Font is { } font)
        {
            sb.Append("body { font-family: ").Append(CssString(font)).Append(", ").Append(SerifStack).Append("; }\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"@page {{ size: {Num(o.PaperSize().Width)}mm {Num(o.PaperSize().Height)}mm; margin: {Num(o.Margin)}mm; }}\n");
        if (o.Columns > 1)
        {
            sb.Append(CultureInfo.InvariantCulture, $"main {{ max-width: {Num(paperW - 2 * o.Margin)}mm; }} .body {{ column-count: {o.Columns}; column-gap: 2em; }}\n");
        }

        sb.Append("</style>\n</head>\n<body class=\"").Append(o.Template).Append("\">\n");
        if (o.Header is { } header)
        {
            sb.Append("<header class=\"running\">").Append(Esc(header)).Append("</header>\n");
        }

        sb.Append("<main>\n");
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
        }

        sb.Append("<div class=\"body\">\n");
        Blocks(doc.Blocks, 2);
        sb.Append("</div>\n");
        if (o.Template == "letter" && o.Signature is { } signature)
        {
            sb.Append("<p class=\"signature\">").Append(Lines(signature.Split('\n'))).Append("</p>\n");
        }

        Footnotes();
        if (bibliography is not null && doc.Cites)
        {
            sb.Append("<section class=\"references\">\n<h2>").Append(Esc(words.References)).Append("</h2>\n<ol class=\"bib").Append(bibliography.Numeric ? " numeric" : "").Append("\">\n");
            foreach (var (label, key, runs) in bibliography.List())
            {
                sb.Append("<li id=\"bib-").Append(Attr(key)).Append("\">");
                if (label is not null)
                {
                    sb.Append("<span class=\"bib-label\">").Append(Esc(label)).Append("</span> ");
                }

                foreach (var (text, italic) in runs)
                {
                    sb.Append(italic ? "<i>" + Esc(text) + "</i>" : Linked(text));
                }

                sb.Append("</li>\n");
            }

            sb.Append("</ol>\n</section>\n");
        }

        if (doc.Sources.Count > 0)
        {
            sb.Append("<footer class=\"sources\"><strong>").Append(Esc(words.Sources)).Append("</strong><ul>\n");
            foreach (string source in doc.Sources)
            {
                sb.Append("<li>").Append(Esc(source)).Append("</li>\n");
            }

            sb.Append("</ul></footer>\n");
        }

        sb.Append("</main>\n");
        if (o.Footer is { } footer)
        {
            sb.Append("<footer class=\"running\">").Append(Esc(footer)).Append("</footer>\n");
        }

        sb.Append("</body>\n</html>\n");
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
        if (o.Abstract is { } abs)
        {
            sb.Append("<section class=\"abstract\"><h2>").Append(Esc(words.Abstract)).Append("</h2>\n<p>");
            Inlines(Markup.Inlines(abs, full: true));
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
        void Row(string label, IEnumerable<string> values)
        {
            string value = string.Join(", ", values);
            if (value.Length > 0)
            {
                sb.Append("<tr><th>").Append(Esc(label)).Append(":</th><td>").Append(Esc(value)).Append("</td></tr>\n");
            }
        }

        Row(words.To, o.To);
        Row(words.From, o.From.Count > 0 ? o.From : o.Authors);
        Row(words.Date, o.Date is null ? [] : [o.Date]);
        Row(words.Subject, o.Subject is null ? [] : [o.Subject]);
        sb.Append("</table>\n</header>\n");
    }

    private void Contents(IEnumerable<DocBlock> blocks)
    {
        sb.Append("<nav class=\"toc\"><h2>").Append(Esc(words.Contents)).Append("</h2>\n");
        ContentsList(blocks);
        sb.Append("</nav>\n");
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
            sb.Append("<li><a href=\"#").Append(SectionId(s)).Append("\">");
            if (numberSections && numbers.Of(s) is { } n)
            {
                sb.Append("<span class=\"num\">").Append(n).Append("</span> ");
            }

            sb.Append(Esc(s.Title)).Append("</a>");
            ContentsList(s.Blocks);
            sb.Append("</li>\n");
        }

        sb.Append("</ol>\n");
    }

    private string SectionId(DocSection s) => s.Label is { } label ? Numbers.Anchor(label) : "sec-" + (numbers.Of(s) ?? "x").Replace('.', '-');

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
                sb.Append("<section id=\"").Append(SectionId(s)).Append("\">\n<h").Append(h).Append('>');
                if (numberSections && numbers.Of(s) is { } n)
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
                sb.Append("<pre class=\"code\"><code").Append(c.Language is "text" ? "" : $" class=\"language-{Attr(c.Language)}\"").Append('>')
                    .Append(Esc(c.Code)).Append("</code></pre>\n");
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
                Table(t, numbers.Of(t), t.Title is null ? null : [new DocText(t.Title)], t.Label);
                break;
            case DocRaw { Format: "html" } raw:
                sb.Append(raw.Text).Append('\n');
                break;
            case DocMarkdown md:
                Blocks(Markup.Markdown(md.Markdown), level);
                break;
            case DocPageBreak:
                sb.Append("<div class=\"page-break\"></div>\n");
                break;
            case DocContents:
                break;
        }
    }

    private void Figure(DocFigure f)
    {
        string? number = numbers.Of(f);
        if (f.Body is DocTable table)
        {
            Table(table, number, f.Caption ?? (table.Title is null ? null : [new DocText(table.Title)]), f.Label ?? table.Label);
            return;
        }

        sb.Append("<figure").Append(f.Label is { } label ? $" id=\"{Numbers.Anchor(label)}\"" : "").Append(">\n");
        if (f.Body is DocImage image)
        {
            Image(image.Picture);
            sb.Append('\n');
        }
        else
        {
            Block(f.Body, 3);
        }

        sb.Append("<figcaption><span class=\"caption-label\">").Append(Esc(words.Figure)).Append(' ').Append(number).Append(f.Caption is null ? "" : ":").Append("</span>");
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
        sb.Append("<img src=\"data:").Append(picture.Mime).Append(";base64,").Append(Convert.ToBase64String(picture.Data)).Append("\" alt=\"").Append(Attr(alt)).Append('"');
        if (picture.Width > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $" width=\"{System.Math.Round(picture.Width)}\"");
        }

        sb.Append('>');
    }

    private void Table(DocTable t, string? number, IReadOnlyList<DocInline>? caption, string? label)
    {
        sb.Append("<figure class=\"table\"").Append(label is not null ? $" id=\"{Numbers.Anchor(label)}\"" : "").Append(">\n");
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
                sb.Append("<br><span class=\"subtitle\">").Append(Esc(sub)).Append("</span>");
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
                sb.Append("<p><em>Source:</em> ").Append(Esc(source)).Append("</p>");
            }

            sb.Append("</div>\n");
        }

        sb.Append("</figure>\n");
    }

    // ----- inlines -----

    private void Inlines(IEnumerable<DocInline> inlines)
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
                    Inlines(s.Inlines);
                    sb.Append("</strong>");
                    break;
                case DocEmphasis e:
                    sb.Append("<em>");
                    Inlines(e.Inlines);
                    sb.Append("</em>");
                    break;
                case DocInlineCode c:
                    sb.Append("<code>").Append(Esc(c.Code)).Append("</code>");
                    break;
                case DocLink l:
                    sb.Append("<a href=\"").Append(Attr(l.Url)).Append("\">");
                    Inlines(l.Inlines);
                    sb.Append("</a>");
                    break;
                case DocInlineMath m:
                    Math(m.Math, display: false);
                    break;
                case DocRef r:
                    if (numbers.Labels.TryGetValue(r.Label, out var target))
                    {
                        sb.Append("<a class=\"ref\" href=\"#").Append(target.Anchor).Append("\">").Append(Esc(target.Text)).Append("</a>");
                    }
                    else
                    {
                        sb.Append(Esc("@" + r.Label));
                    }

                    break;
                case DocCite c when bibliography is not null:
                    sb.Append("<a class=\"cite\" href=\"#bib-").Append(Attr(c.Key)).Append("\">").Append(Esc(bibliography.Cite(c.Key))).Append("</a>");
                    break;
                case DocCite c:
                    sb.Append(Esc("[@" + c.Key + "]"));
                    break;
                case DocFootnote f:
                    footnotes.Add(f.Blocks);
                    int n = footnotes.Count;
                    sb.Append(CultureInfo.InvariantCulture, $"<sup class=\"fnref\"><a href=\"#fn-{n}\" id=\"fnref-{n}\">{n}</a></sup>");
                    break;
            }
        }
    }

    private void Math(string math, bool display)
    {
        if (maths.Of(math, display) is { } drawn)
        {
            sb.Append("<img class=\"math").Append(display ? " display" : "").Append("\" src=\"data:image/svg+xml;base64,").Append(Convert.ToBase64String(drawn.Data))
                .Append("\" alt=\"").Append(Attr(math.Trim())).Append('"')
                .Append(CultureInfo.InvariantCulture, $" style=\"width:{Num(drawn.Width)}pt;height:{Num(drawn.Height)}pt")
                .Append(display ? "" : $";vertical-align:-{Num(drawn.Descent)}pt").Append("\">");
        }
        else
        {
            sb.Append("<code class=\"math\">").Append(Esc(math.Trim())).Append("</code>");
        }
    }

    private void Footnotes()
    {
        if (footnotes.Count == 0)
        {
            return;
        }

        sb.Append("<section class=\"footnotes\">\n<ol>\n");
        // a footnote can hold footnotes of its own, which join the end of the list
        for (int i = 0; i < footnotes.Count; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<li id=\"fn-{i + 1}\">");
            var blocks = footnotes[i];
            if (blocks is [DocParagraph only])
            {
                Inlines(only.Inlines);
            }
            else
            {
                Blocks(blocks, 4);
            }

            sb.Append(CultureInfo.InvariantCulture, $" <a class=\"fnback\" href=\"#fnref-{i + 1}\">↩</a></li>\n");
        }

        sb.Append("</ol>\n</section>\n");
        footnotes.Clear();
    }

    private static string Lines(IEnumerable<string> lines) => string.Join("<br>", lines.Select(Esc));

    private static string Linked(string text)
    {
        string escaped = Esc(text);
        int at = text.IndexOf("https://", StringComparison.Ordinal);
        if (at < 0)
        {
            return escaped;
        }

        string url = text[at..].Trim();
        return Esc(text[..at]) + $"<a href=\"{Attr(url)}\">{Esc(url)}</a>";
    }

    private static bool Color(string color) => color.StartsWith('#') && color.Length is 4 or 7 && color[1..].All(char.IsAsciiHexDigit);

    private static string Esc(string text) => WebUtility.HtmlEncode(text);

    private static string Attr(string text) => WebUtility.HtmlEncode(text);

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
        @media print {
          body { background: #fff; font-size: 11pt; }
          main { max-width: none; padding: 0; min-height: 0; }
          a { color: inherit; }
          header.running, footer.running { display: none; }
          header.title-page { min-height: 90vh; break-after: page; }
        }
        """;
}
