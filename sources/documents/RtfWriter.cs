using System.Globalization;
using System.Text;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document in the Rich Text Format, which every word processor reads: the same styles, numbered captions,
/// footnotes, links and tables as the Word file, with formulas and charts as pictures.
/// </summary>
public sealed class RtfWriter
{
    private readonly Prepared doc;
    private readonly Options o;
    private readonly StringBuilder sb = new();
    private readonly List<string> fonts = [];
    private readonly List<string> colors = [];
    private readonly Dictionary<string, StyleDef> styles;
    private readonly List<string> order;
    private readonly SortedDictionary<int, bool> lists = [];
    private bool plainFootnotes;

    private RtfWriter(Prepared doc)
    {
        this.doc = doc;
        o = doc.Options;
        var all = StyleSheet.For(o);
        var byId = all.ToDictionary(s => s.Id, StringComparer.Ordinal);
        styles = all.ToDictionary(s => s.Id, s => StyleSheet.Resolved(byId, s), StringComparer.Ordinal);
        order = [.. all.Select(s => s.Id)];
        fonts.AddRange([StyleSheet.BodyFont(o), StyleSheet.CodeFont]);
    }

    public static byte[] Write(Prepared doc)
    {
        var w = new RtfWriter(doc);
        w.Body(FlowBuilder.Build(doc, _ => false));
        string body = w.sb.ToString();
        w.sb.Clear();
        w.Head();
        w.sb.Append(body).Append("}\n");
        return Encoding.ASCII.GetBytes(w.sb.ToString());
    }

    private int Color(string rgb)
    {
        int at = colors.IndexOf(rgb);
        if (at < 0)
        {
            colors.Add(rgb);
            at = colors.Count - 1;
        }

        return at + 1;
    }

    // ----- head -----

    private void Head()
    {
        int language = Word.LanguageId(o.Lang);

        // the styles name colours, so they are written before the colour table is
        var sheet = new StringBuilder("{\\stylesheet\n");
        foreach (string id in order)
        {
            var s = styles[id];
            int number = order.IndexOf(id);
            sheet.Append(s.Character ? "{\\*\\cs" : "{\\s").Append(number).Append(s.Character ? "\\additive" + Character(s) : Paragraph(s) + Character(s))
                .Append(s.BasedOn is { } based ? $"\\sbasedon{order.IndexOf(based)}" : "").Append(s.Next is { } next ? $"\\snext{order.IndexOf(next)}" : "")
                .Append(s.Listed ? "\\sqformat" : "").Append(' ').Append(s.Name).Append(";}\n");
        }

        sheet.Append("}\n");
        sb.Append(CultureInfo.InvariantCulture, $"{{\\rtf1\\ansi\\ansicpg1252\\uc1\\deff0\\deflang{language}\n{{\\fonttbl");
        for (int i = 0; i < fonts.Count; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{{\\f{i}{(i == 1 ? "\\fmodern\\fprq1" : "\\froman\\fprq2")}\\fcharset0 {Text(fonts[i])};}}");
        }

        sb.Append("}\n{\\colortbl;");
        foreach (string c in colors)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\\red{Convert.ToInt32(c[..2], 16)}\\green{Convert.ToInt32(c[2..4], 16)}\\blue{Convert.ToInt32(c[4..], 16)};");
        }

        sb.Append("}\n").Append(sheet);
        ListTables();
        sb.Append("{\\info");
        foreach (var (name, value) in new[] { ("title", o.Title), ("author", o.Authors.Count > 0 ? string.Join("; ", o.Authors) : null), ("subject", o.Subject) })
        {
            sb.Append(value is null ? "" : $"{{\\{name} {Text(value)}}}");
        }

        sb.Append("}\n");
        var (w, h) = o.PaperSize();
        int m = Units.Twips(o.Margin);
        sb.Append(CultureInfo.InvariantCulture, $"\\paperw{Units.Twips(w)}\\paperh{Units.Twips(h)}\\margl{m}\\margr{m}\\margt{m}\\margb{m}{(o.Landscape ? "\\landscape" : "")}\\widowctrl\\ftnbj\\fet0\n");
    }

    /// <summary>Every list is one of its own, so numbered lists start again from 1.</summary>
    private void ListTables()
    {
        if (lists.Count == 0)
        {
            return;
        }

        sb.Append("{\\*\\listtable\n");
        foreach (var (id, ordered) in lists)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{{\\list\\listtemplateid{id}");
            for (int depth = 0; depth < 9; depth++)
            {
                int left = Word.ListIndent(new ListPlace(id, ordered, depth, 1));
                string text = ordered ? $"{{\\leveltext\\'02\\'{depth:x2}.;}}{{\\levelnumbers\\'01;}}" : $"{{\\leveltext\\'01{Text(Word.Bullet(depth).ToString())};}}{{\\levelnumbers;}}";
                sb.Append(CultureInfo.InvariantCulture, $"{{\\listlevel\\levelnfc{(ordered ? 0 : 23)}\\levelnfcn{(ordered ? 0 : 23)}\\leveljc0\\leveljcn0\\levelfollow0\\levelstartat1{text}\\f0\\fi-{(ordered ? 400 : 360)}\\li{left}\\jclisttab\\tx{left}}}\n");
            }

            sb.Append(CultureInfo.InvariantCulture, $"\\listid{1000 + id}}}\n");
        }

        sb.Append("}\n{\\*\\listoverridetable");
        foreach (int id in lists.Keys)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{{\\listoverride\\listid{1000 + id}\\listoverridecount0\\ls{id}}}");
        }

        sb.Append("}\n");
    }

    /// <summary>A style's paragraph formatting, which RTF repeats in every paragraph.</summary>
    private string Paragraph(StyleDef s)
    {
        var p = new StringBuilder(s.Align switch { "center" => "\\qc", "right" => "\\qr", "both" => "\\qj", _ => "\\ql" });
        p.Append(CultureInfo.InvariantCulture, $"\\sb{s.Before ?? 0}\\sa{s.After ?? 0}");
        if (s.Line is int line)
        {
            p.Append(CultureInfo.InvariantCulture, $"\\sl{(s.LineExact ? -line : line)}\\slmult{(s.LineExact ? 0 : 1)}");
        }

        p.Append(CultureInfo.InvariantCulture, $"\\li{s.Left ?? 0}\\ri{s.Right ?? 0}\\fi{-(s.Hanging ?? 0)}");
        p.Append(s.KeepNext ? "\\keepn" : "").Append(s.Outline is int level ? $"\\keep\\outlinelevel{level}" : "").Append(s.PageBreakBefore ? "\\pagebb" : "");
        p.Append(s.Tab is int tab ? $"\\tx{tab}" : "").Append(s.Fill is { } fill ? $"\\cbpat{Color(fill)}" : "");
        p.Append(s.RuleTop is { } top ? $"\\brdrt\\brdrs\\brdrw10\\brsp80\\brdrcf{Color(top)}" : "").Append(s.RuleLeft is { } left ? $"\\brdrl\\brdrs\\brdrw45\\brsp160\\brdrcf{Color(left)}" : "");
        return p.Append(s.Id == "ListParagraph" ? "\\contextualspace" : "").ToString();
    }

    private string Character(StyleDef s)
        => (s.Mono ? "\\f1" : s.Character ? "" : "\\f0") + (s.Size is int size ? $"\\fs{size}" : "") + (s.Bold ? "\\b" : "") + (s.Italic ? "\\i" : "") + (s.Color is { } color ? $"\\cf{Color(color)}" : "")
            + (s.Character && s.Fill is { } fill ? $"\\chcbpat{Color(fill)}" : "") + (s.Super ? "\\super" : "");

    // ----- blocks -----

    private void Body(IReadOnlyList<Flow> flow)
    {
        bool titled = flow.Any(f => f is TitlePageEnd);
        if (titled)
        {
            sb.Append("\\sectd\\vertalc\n");
        }
        else
        {
            Section();
        }

        foreach (var block in flow)
        {
            switch (block)
            {
                case Para p:
                    Paragraph(p);
                    break;
                case EquationFlow e:
                    Paragraph(Word.Line(e, o));
                    break;
                case TableFlow t:
                    Table(t);
                    break;
                case ContentsFlow c:
                    Contents(c);
                    break;
                case TitlePageEnd:
                    sb.Append("\\sect");
                    Section();
                    break;
            }
        }
    }

    /// <summary>The settings of the pages with text, with their header and footer.</summary>
    private void Section()
    {
        sb.Append("\\sectd").Append(o.Columns > 1 ? $"\\cols{o.Columns}\\colsx{Units.ColumnGap}" : "")
            .Append(CultureInfo.InvariantCulture, $"\\headery{Units.Twips(o.Margin) / 2}\\footery{Units.Twips(o.Margin) / 2}").Append(o.Template == "letter" && o.Header is not null ? "\\titlepg" : "").Append('\n');
        if (o.Header is { } header)
        {
            sb.Append("{\\header ");
            Paragraph(new Para("Header", [new TextRun(header, TextStyle.Plain)]));
            sb.Append("}\n");
        }

        if (o.Footer is not null || o.PageNumbers)
        {
            int width = Units.Twips(o.PaperSize().Width - 2 * o.Margin);
            sb.Append("{\\footer ").Append(Start(new Para("Footer", []) { Align = o.Footer is not null && o.PageNumbers ? "left" : null, Tabs = o.Footer is not null && o.PageNumbers ? [(width, "right")] : [] }))
                .Append(Text(o.Footer ?? "")).Append(o.PageNumbers ? (o.Footer is null ? "" : "\\tab ") + "{\\field{\\*\\fldinst PAGE}{\\fldrslt 1}}" : "").Append("\\par}\n");
        }
    }

    private void Paragraph(Para p, bool inTable = false, string end = "\\par\n")
    {
        sb.Append(Start(p, inTable));
        if (p.List is { Marker: true } place)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{{\\listtext {(place.Ordered ? place.Number + "." : Text(Word.Bullet(place.Depth).ToString()))}\\tab}}");
        }

        Runs(p.Runs);
        sb.Append(p.PageBreak ? "\\page" : "").Append(end);
    }

    /// <summary>What a paragraph starts with: its style, and how it differs from it.</summary>
    private string Start(Para p, bool inTable = false)
    {
        var s = styles[p.Style];
        s = s with { Align = p.Align ?? s.Align, Before = p.Before ?? s.Before, After = p.After ?? s.After, KeepNext = s.KeepNext || p.KeepNext };
        string list = "";
        if (p.List is { } place)
        {
            int left = Word.ListIndent(place);
            s = s with { Left = left, Hanging = place.Marker ? (place.Ordered ? 400 : 360) : null, Tab = place.Marker ? left : null };
            if (place.Marker)
            {
                lists[place.List] = place.Ordered;
                list = $"\\ls{place.List}\\ilvl{place.Depth}";
            }
        }

        return $"\\pard\\plain{(inTable ? "\\intbl" : "")}\\s{order.IndexOf(p.Style)}{Paragraph(s)}{list}"
            + string.Concat(p.Tabs.Select(t => (t.Align switch { "center" => "\\tqc", "right" => "\\tqr", _ => "" }) + $"\\tx{t.Position}"))
            + (p.Rule ? $"\\brdrb\\brdrs\\brdrw30\\brsp20\\brdrcf{Color(StyleSheet.Ink)}" : "") + Character(s) + " ";
    }

    private void Contents(ContentsFlow c)
    {
        var paragraphs = Word.Entries(c);
        string? field = Word.ContentsField(c, doc);
        Paragraph(paragraphs[0]);
        for (int i = 1; i < paragraphs.Count; i++)
        {
            if (i == 1 && field is not null)
            {
                sb.Append("{\\field\\flddirty{\\*\\fldinst ").Append(Text(field)).Append("}{\\fldrslt ");
            }

            bool last = i == paragraphs.Count - 1;
            Paragraph(paragraphs[i], end: last && field is not null ? "}}\\par\n" : "\\par\n");
        }
    }

    private void Table(TableFlow t)
    {
        foreach (var row in t.Rows)
        {
            sb.Append("\\trowd\\trgaph113").Append(t.Plain ? "\\trleft0" : "\\trqc").Append("\\trkeep").Append(row.Header ? "\\trhdr" : "");
            int column = 0, right = 0;
            foreach (var cell in row.Cells)
            {
                sb.Append(Border('t', cell.Top)).Append(Border('b', cell.Bottom)).Append(cell.Fill is { } fill ? $"\\clcbpat{Color(fill)}" : "");
                right += t.Widths.Skip(column).Take(cell.Span).Sum();
                sb.Append(CultureInfo.InvariantCulture, $"\\cellx{right}");
                column += cell.Span;
            }

            sb.Append('\n');
            foreach (var cell in row.Cells)
            {
                for (int i = 0; i < cell.Content.Count; i++)
                {
                    Paragraph(cell.Content[i], inTable: true, i == cell.Content.Count - 1 ? "\\cell\n" : "\\par\n");
                }
            }

            sb.Append("\\row\n");
        }
    }

    private string Border(char side, int size) => size == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"\\clbrdr{side}\\brdrs\\brdrw{size * 20 / 8}\\brdrcf{Color(StyleSheet.Ink)}");

    // ----- runs -----

    private void Runs(IEnumerable<Run> runs)
    {
        foreach (var run in runs)
        {
            switch (run)
            {
                case TextRun t:
                    var s = t.Style;
                    string format = (s.Url is not null ? $"\\cs{order.IndexOf("Hyperlink")}" + Character(styles["Hyperlink"]) : s.Code ? $"\\cs{order.IndexOf("InlineCode")}" + Character(styles["InlineCode"]) : "")
                        + (s.Bold ? "\\b" : "") + (s.Italic ? "\\i" : "") + (s.Color is { } color ? $"\\cf{Color(color)}" : "") + (s.Size is int size ? $"\\fs{size}" : "") + (s.Super ? "\\super" : "");
                    string text = format.Length == 0 ? Text(t.Text) : $"{{{format} {Text(t.Text)}}}";
                    string? link = s.Url is { } url ? $"HYPERLINK \"{Text(url.Replace("\"", "%22", StringComparison.Ordinal))}\"" : s.Anchor is { } anchor ? $"HYPERLINK \\\\l \"{anchor}\"" : null;
                    sb.Append(link is null ? text : $"{{\\field{{\\*\\fldinst {link}}}{{\\fldrslt {text}}}}}");
                    break;
                case PictureRun p:
                    Picture(p);
                    break;
                case BookmarkRun b:
                    sb.Append("{\\*\\bkmkstart ").Append(b.Name).Append('}');
                    Runs(b.Runs);
                    sb.Append("{\\*\\bkmkend ").Append(b.Name).Append('}');
                    break;
                case NoteRun n when !plainFootnotes:
                    string mark = $"{{\\cs{order.IndexOf("FootnoteReference")}\\super\\chftn}}";
                    sb.Append(mark).Append("{\\footnote ");
                    plainFootnotes = true;
                    for (int i = 0; i < n.Paragraphs.Count; i++)
                    {
                        sb.Append(Start(n.Paragraphs[i])).Append(i == 0 ? mark + " " : "");
                        Runs(n.Paragraphs[i].Runs);
                        sb.Append(i < n.Paragraphs.Count - 1 ? "\\par\n" : "");
                    }

                    plainFootnotes = false;
                    sb.Append('}');
                    break;
            }
        }
    }

    private void Picture(PictureRun p)
    {
        int width = (int)Math.Round(p.Width * 20), height = (int)Math.Round(p.Height * 20);
        sb.Append('{').Append(p.Descent > 0 ? $"\\dn{(int)Math.Round(p.Descent * 2)}" : "")
            .Append("{\\*\\shppict{\\pict{\\*\\picprop{\\sp{\\sn wzDescription}{\\sv ").Append(Text(p.Alt)).Append("}}}")
            .Append(p.Mime == "image/jpeg" ? "\\jpegblip" : "\\pngblip")

            // the size of the picture itself is in hundredths of a millimetre
            .Append(CultureInfo.InvariantCulture, $"\\picw{(int)Math.Round(p.Width * 35.28)}\\pich{(int)Math.Round(p.Height * 35.28)}\\picwgoal{width}\\pichgoal{height}\n");
        string hex = Convert.ToHexString(p.Data);
        for (int i = 0; i < hex.Length; i += 128)
        {
            sb.Append(hex, i, Math.Min(128, hex.Length - i)).Append('\n');
        }

        sb.Append("}}}");
    }

    /// <summary>Text for RTF, which is ASCII: other characters go by number, with ? for programs that do not know them.</summary>
    private static string Text(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case '\\' or '{' or '}':
                    sb.Append('\\').Append(c);
                    break;
                case '\t':
                    sb.Append("\\tab ");
                    break;
                case '\n':
                    sb.Append("\\line ");
                    break;
                case < ' ':
                    break;
                case ' ' when i > 0 && text[i - 1] == ' ':
                    // LibreOffice reads more spaces than there are when several follow each other as they are
                    sb.Append("\\u32?");
                    break;
                case < '\u007F':
                    sb.Append(c);
                    break;
                default:
                    sb.Append(CultureInfo.InvariantCulture, $"\\u{(short)c}?");
                    break;
            }
        }

        return sb.ToString();
    }
}
