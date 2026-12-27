using System.Xml.Linq;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

// What a document becomes for the word processor formats (.docx, .rtf, .doc, .odt): styled paragraphs, tables and
// pictures in order. FlowBuilder makes it once, and each writer only has to know its own file format.

/// <summary>How a run of text differs from its paragraph's style.</summary>
/// <param name="Color">rrggbb, without the #.</param>
/// <param name="Size">Half points, or null for the paragraph's size.</param>
/// <param name="Url">A web address the text links to.</param>
/// <param name="Anchor">A bookmark in the document the text links to.</param>
public sealed record TextStyle(bool Bold = false, bool Italic = false, bool Code = false, bool Super = false, string? Color = null, int? Size = null,
    string? Url = null, string? Anchor = null)
{
    public static readonly TextStyle Plain = new();
}

/// <summary>Something inside a paragraph.</summary>
public abstract record Run;

/// <summary>Text; a tab or a line break in it is one in the document.</summary>
public sealed record TextRun(string Text, TextStyle Style) : Run;

/// <summary>A picture on the line, in points. <paramref name="Descent"/> is how far it reaches below the baseline.</summary>
public sealed record PictureRun(byte[] Data, string Mime, double Width, double Height, string Alt, double Descent = 0, byte[]? Svg = null) : Run
{
    /// <summary>What the picture shows as data, when it is a chart that office programs can draw themselves.</summary>
    public ChartPlot? Chart { get; init; }
}

/// <summary>A formula the format has maths for.</summary>
public sealed record MathRun(string Source, XElement MathMl) : Run;

/// <summary>A place links can point to.</summary>
public sealed record BookmarkRun(string Name, IReadOnlyList<Run> Runs) : Run;

/// <summary>A footnote's mark, and the note.</summary>
public sealed record NoteRun(IReadOnlyList<Para> Paragraphs) : Run;

/// <summary>A block of the document.</summary>
public abstract record Flow;

/// <summary>A paragraph. Distances are in twips, a twentieth of a point.</summary>
public sealed record Para(string Style, IReadOnlyList<Run> Runs) : Flow
{
    /// <summary>left, right, center or both, when not the style's.</summary>
    public string? Align { get; init; }

    public int? Before { get; init; }

    public int? After { get; init; }

    public bool KeepNext { get; init; }

    /// <summary>The list the paragraph is an item of; a paragraph that continues an item has <c>Marker</c> false.</summary>
    public ListPlace? List { get; init; }

    public IReadOnlyList<(int Position, string Align)> Tabs { get; init; } = [];

    /// <summary>A line under the paragraph.</summary>
    public bool Rule { get; init; }

    /// <summary>Starts a new page after the paragraph.</summary>
    public bool PageBreak { get; init; }
}

/// <summary>A paragraph's place in a list: which list (from 1), how deep (from 0), and whether it has the bullet or number.</summary>
public sealed record ListPlace(int List, bool Ordered, int Depth, int Number, bool Marker = true);

/// <summary>A displayed formula, with its number and the bookmark of its label.</summary>
public sealed record EquationFlow(Run Formula, string? Number, string? Anchor) : Flow;

/// <summary>A table with fixed column widths in twips.</summary>
/// <param name="Plain">A table that only sets text side by side, across the text's width.</param>
public sealed record TableFlow(IReadOnlyList<int> Widths, IReadOnlyList<FlowRow> Rows, bool Plain = false) : Flow;

public sealed record FlowRow(IReadOnlyList<FlowCell> Cells, bool Header);

/// <summary>A table cell. Borders are in eighths of a point, 0 for none.</summary>
public sealed record FlowCell(IReadOnlyList<Para> Content, int Top = 0, int Bottom = 0, int Span = 1, string? Fill = null);

/// <summary>A table of contents, or a list of figures, tables or listings.</summary>
/// <param name="Kind">sections, figures, tables or listings.</param>
public sealed record ContentsFlow(string Title, string Kind, IReadOnlyList<(int Level, IReadOnlyList<Run> Text, string Anchor)> Entries) : Flow;

/// <summary>Where the title page ends and the pages with headers and footers begin.</summary>
public sealed record TitlePageEnd : Flow;

/// <summary>Makes the <see cref="Flow"/> of a document.</summary>
public sealed class FlowBuilder
{
    private const string Grey = "5B5B66";

    private readonly Prepared doc;
    private readonly Options o;
    private readonly Words words;
    private readonly Numbers numbers;
    private readonly Typeset typeset;
    private readonly Pictures pictures;
    private readonly Func<XElement, bool> hasMaths;
    private readonly List<Flow> body = [];
    private int lists;
    private bool inNote;
    private bool referencesPlaced;

    private FlowBuilder(Prepared doc, Func<XElement, bool> hasMaths, bool svg)
    {
        this.doc = doc;
        this.hasMaths = hasMaths;
        o = doc.Options;
        words = doc.Words;
        numbers = doc.Numbers;
        typeset = Typeset.Of(doc);
        pictures = Pictures.Of(doc, (math, display) => typeset.Math(math, display) is { } m && hasMaths(m), svg);
    }

    /// <summary>The document's flow.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="hasMaths">Whether the format can write a formula itself; the others become pictures.</param>
    /// <param name="svg">Whether the format takes SVG pictures beside their PNG copies.</param>
    public static List<Flow> Build(Prepared doc, Func<XElement, bool> hasMaths, bool svg = false)
    {
        var builder = new FlowBuilder(doc, hasMaths, svg);
        builder.Document();
        builder.OneBreak();
        return builder.body;
    }

    /// <summary>A report's chapters start on a new page by themselves, so a page break right before one would leave an empty page.</summary>
    private void OneBreak()
    {
        for (int i = body.Count - 2; i >= 0 && o.Template == "report"; i--)
        {
            if (body[i] is Para { PageBreak: true } before && body[i + 1] is Para { Style: "Heading1" })
            {
                body[i] = before with { PageBreak = false };
                if (before.Runs.Count == 0)
                {
                    body.RemoveAt(i);
                }
            }
        }
    }

    /// <summary>The width of a text column in twips.</summary>
    public static int TextWidth(Options o) => (int)Math.Round((o.PaperSize().Width - 2 * o.Margin) * Units.TwipsPerMm / o.Columns - (o.Columns - 1) * Units.ColumnGap / (double)o.Columns);

    // ----- document -----

    private void Document()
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
                break;
            default:
                TitleBlock();
                break;
        }

        if (o.Toc)
        {
            Contents();
        }

        foreach (string kind in o.Lists)
        {
            ListOf(kind);
        }

        if ((o.Toc || o.Lists.Count > 0) && o.TitlePage)
        {
            body.Add(new Para("Normal", []) { PageBreak = true });
        }

        Blocks(doc.Blocks, 1, null);
        if (o.Template == "letter" && o.Signature is { } signature)
        {
            body.Add(new Para("Normal", [Text(signature)]) { Before = 720, Align = "left" });
        }

        if (!referencesPlaced)
        {
            References();
        }

        if (doc.Sources.Count > 0)
        {
            body.Add(new Para("SourcesHeading", [Text(words.Sources)]));
            body.AddRange(doc.Sources.Select(s => new Para("Sources", [Text(s)])));
        }
    }

    private static TextRun Text(string text, TextStyle? style = null) => new(text.Replace("\r", "", StringComparison.Ordinal), style ?? TextStyle.Plain);

    private void TitleBlock()
    {
        void Line(string style, string? text)
        {
            if (text is not null)
            {
                body.Add(new Para(style, [Text(text)]));
            }
        }

        Line("Title", o.Title);
        Line("Subtitle", o.Subtitle);
        Line("Author", o.Authors.Count > 0 ? string.Join("     ", o.Authors) : null);
        Line("Date", o.Date);
        if (o.TitlePage && (o.Title is not null || o.Authors.Count > 0))
        {
            body.Add(new TitlePageEnd());
        }

        if (o.Abstract is { } text)
        {
            Line("AbstractTitle", words.Abstract);
            body.Add(new Para("Abstract", Inlines(doc.Abstract)));
        }
    }

    private void Letter()
    {
        if (o.From.Count > 0)
        {
            body.Add(new Para("Normal", [Text(string.Join('\n', o.From))]) { Align = "right" });
        }

        if (o.To.Count > 0)
        {
            body.Add(new Para("Normal", [Text(string.Join('\n', o.To))]) { Align = "left", Before = 360 });
        }

        if (o.Date is { } date)
        {
            body.Add(new Para("Normal", [Text(date)]) { Align = "right", Before = 240 });
        }

        if ((o.Subject ?? o.Title) is { } subject)
        {
            body.Add(new Para("Normal", [Text(subject, new TextStyle(Bold: true))]) { Align = "left", Before = 240 });
        }
    }

    private void Memo()
    {
        body.Add(new Para("Title", [Text(o.Title ?? words.Memo)]) { Align = "left" });
        foreach (var (label, value) in doc.MemoRows())
        {
            body.Add(new Para("Normal", [Text(label + ":", new TextStyle(Bold: true)), Text("\t" + value)]) { Align = "left", After = 40, Tabs = [(1440, "left")] });
        }

        body.Add(new Para("Normal", []) { After = 240, Rule = true });
    }

    private void Contents()
    {
        var entries = new List<(int, IReadOnlyList<Run>, string)>();
        void Walk(IEnumerable<DocBlock> items, int level)
        {
            foreach (var s in items.OfType<DocSection>())
            {
                if (level <= 3)
                {
                    entries.Add((level, [Text((o.Numbering && numbers.Of(s) is { } n ? n + "  " : "") + s.Title)], Bookmark(numbers.AnchorOf(s)!)));
                }

                Walk(s.Blocks, level + 1);
            }
        }

        Walk(doc.Blocks, 1);
        body.Add(new ContentsFlow(words.Contents, "sections", entries));
    }

    private void ListOf(string kind)
    {
        var entries = numbers.Listed(doc.Blocks, kind).Select(f =>
        {
            string label = $"{numbers.WordFor(kind)} {f.Number}";
            var caption = Inlines(Prepared.WithoutNotes(f.Caption));
            return (1, (IReadOnlyList<Run>)(caption.Count == 0 ? [Text(label)] : [Text(label + ": "), .. caption]), Bookmark(numbers.AnchorOf(f.Block)!));
        }).ToList();
        body.Add(new ContentsFlow(words.ListOf(kind), kind, entries));
    }

    private void References()
    {
        if (typeset.References.Count == 0)
        {
            return;
        }

        body.Add(new Para("Heading1", [Text(words.References)]));
        foreach (var entry in typeset.References)
        {
            List<Run> runs = [.. entry.Text.Select(Rich)];
            if (entry.Label is { } label)
            {
                runs.Insert(0, Text(label + "\t"));
            }

            body.Add(new Para("Bibliography", [new BookmarkRun(Bookmark("bib-" + entry.Key), runs)]));
        }
    }

    /// <summary>A bookmark's name: Word allows letters, digits and _, starting with a letter, up to 40.</summary>
    private string Bookmark(string anchor)
    {
        if (!bookmarks.TryGetValue(anchor, out string? name))
        {
            name = new string([.. anchor.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')]);
            name = name.Length > 32 ? name[..32] : name;
            string unique = name;
            for (int i = 2; bookmarks.ContainsValue(unique); i++)
            {
                unique = $"{name}_{i}";
            }

            name = bookmarks[anchor] = unique;
        }

        return name;
    }

    private readonly Dictionary<string, string> bookmarks = new(StringComparer.Ordinal);

    // ----- blocks -----

    private void Blocks(IEnumerable<DocBlock> blocks, int level, ListPlace? item)
    {
        foreach (var block in blocks)
        {
            Block(block, level, item);
        }
    }

    /// <summary>Adds a block; <paramref name="item"/> is the list item it continues, if any.</summary>
    private void Block(DocBlock block, int level, ListPlace? item)
    {
        switch (block)
        {
            case DocParagraph p:
                body.Add(new Para(item is null ? "Normal" : "ListParagraph", Inlines(p.Inlines)) { List = item });
                break;
            case DocSection s:
                string number = o.Numbering && numbers.Of(s) is { } n ? n + "\u2003" : "";
                body.Add(new Para($"Heading{Math.Min(level, 6)}", [new BookmarkRun(Bookmark(numbers.AnchorOf(s)!), [Text(number + s.Title)])]));
                Blocks(s.Blocks, level + 1, null);
                break;
            case DocList l:
                List(l, level, item);
                break;
            case DocCode c:
                Code(c);
                break;
            case DocMath m:
                Equation(m);
                break;
            case DocQuote q:
                foreach (var part in q.Blocks)
                {
                    if (part is DocParagraph quoted)
                    {
                        body.Add(new Para("Quote", Inlines(quoted.Inlines)));
                    }
                    else
                    {
                        Block(part, level, null);
                    }
                }

                break;
            case DocImage i:
                body.Add(new Para("Picture", [Chart(i)]));
                break;
            case DocFigure f:
                Figure(f);
                break;
            case DocTable t:
                Table(t, numbers.Of(t), t.Title is null ? null : [Text(t.Title)], numbers.AnchorOf(t));
                break;
            case DocSides sides:
                Sides(sides);
                break;
            case DocRaw raw:
                body.Add(new Para("Normal", [Text(Prepared.OnlyIn(raw), new TextStyle(Italic: true))]));
                break;
            case DocPageBreak:
                body.Add(new Para("Normal", []) { PageBreak = true });
                break;
            case DocContents:
                Contents();
                break;
            case DocListOf list:
                ListOf(list.Kind);
                break;
            case DocReferences:
                referencesPlaced = true;
                References();
                break;
        }
    }

    private void List(DocList list, int level, ListPlace? outer)
    {
        int id = ++lists;
        int depth = Math.Min(outer is null ? 0 : outer.Depth + 1, 8);
        int number = 0;
        foreach (var item in list.Items)
        {
            var place = new ListPlace(id, list.Ordered, depth, ++number);
            foreach (var part in item)
            {
                // the first paragraph has the bullet, the rest of the item is set in as far
                Block(part, level, place);
                place = place with { Marker = false };
            }

            if (item.Count == 0)
            {
                body.Add(new Para("ListParagraph", []) { List = place });
            }
        }
    }

    private void Code(DocCode c)
    {
        foreach (var line in typeset.Code(c))
        {
            body.Add(new Para("Code", line.Count == 0 ? [Text(" ")] : [.. line.Select(Rich)]));
        }

        body.Add(new Para("CodeEnd", []));
    }

    private void Equation(DocMath m)
        => body.Add(new EquationFlow(Formula(m.Math, display: true), numbers.Of(m) is { } n ? $"({n})" : null, numbers.AnchorOf(m) is { } anchor ? Bookmark(anchor) : null));

    private Run Formula(string math, bool display)
    {
        if (typeset.Math(math, display) is { } native && hasMaths(native))
        {
            return new MathRun(math.Trim(), native);
        }

        return pictures.Formula(math, display) is { } drawn
            ? Fitted(new PictureRun(drawn.Data, "image/png", drawn.Width, drawn.Height, math.Trim(), drawn.Descent))
            : Text(math.Trim(), new TextStyle(Italic: true));
    }

    private void Figure(DocFigure f)
    {
        string number = numbers.Of(f)!;
        string anchor = numbers.AnchorOf(f)!;
        if (f.Body is DocTable table)
        {
            Table(table, number, f.Caption is not null ? Inlines(f.Caption) : table.Title is null ? null : [Text(table.Title)], anchor);
            return;
        }

        if (f.Body is DocImage image)
        {
            body.Add(new Para("Picture", [Chart(image)]) { KeepNext = true });
        }
        else
        {
            Block(f.Body, 3, null);
        }

        body.Add(new Para("Caption", [Caption(numbers.WordFor(Numbers.KindOf(f)), number, f.Caption is null ? null : Inlines(f.Caption), anchor)]));
    }

    private BookmarkRun Caption(string word, string number, IReadOnlyList<Run>? caption, string anchor)
        => new(Bookmark(anchor), [Text($"{word} {number}{(caption is null ? "" : ":")}", new TextStyle(Bold: true)), .. caption is null ? [] : new[] { Text(" ") }.Concat(caption)]);

    private void Sides(DocSides sides)
    {
        static Para[] Cell(IReadOnlyList<DocSideLine> lines, bool first) => [.. (lines.Count == 0 ? [new DocSideLine("")] : lines).Select((l, i) => new Para("TableText",
            [Text(l.Text, l.Kind switch { "title" => new TextStyle(Bold: true, Size: 44), "label" => new TextStyle(Color: Grey), _ => null })]) { Align = "left", Before = i == 0 && !first ? 240 : null })];

        int width = TextWidth(o);
        body.Add(new TableFlow([width / 2, width - width / 2],
            [.. sides.Rows.Select((r, i) => new FlowRow([new FlowCell(Cell(r.Left, i == 0)), new FlowCell(Cell(r.Right, i == 0))], false))], Plain: true));
        body.Add(new Para("AfterTable", []) { After = 240 });
    }

    private void Table(DocTable t, string? number, IReadOnlyList<Run>? caption, string? anchor)
    {
        if (number is not null || caption is not null)
        {
            List<Run> title = number is null ? [.. caption!] : [Caption(words.Table, number, caption, anchor!)];
            if (t.Subtitle is { } subtitle)
            {
                title.Add(Text("\n" + subtitle, new TextStyle(Color: Grey)));
            }

            body.Add(new Para("TableCaption", title) { KeepNext = true });
        }

        const int Heavy = 12, Middle = 6, Light = 4;
        int n = t.Columns.Count;
        var rows = new List<FlowRow>();
        FlowCell Header(string text, string align, int bottom, int span = 1)
            => new([new Para("TableHeader", [Text(text, new TextStyle(Bold: true))]) { Align = align }], rows.Count == 0 ? Heavy : 0, bottom, span);

        foreach (int level in (t.Spanners ?? []).Select(s => s.Level).Distinct().OrderDescending())
        {
            var cells = new List<FlowCell>();
            int column = 0;
            foreach (var s in t.Spanners!.Where(s => s.Level == level).OrderBy(s => s.First))
            {
                for (; column < s.First; column++)
                {
                    cells.Add(Header("", "center", 0));
                }

                cells.Add(Header(s.Label, "center", Light, s.Last - s.First + 1));
                column = s.Last + 1;
            }

            for (; column < n; column++)
            {
                cells.Add(Header("", "center", 0));
            }

            rows.Add(new FlowRow(cells, true));
        }

        rows.Add(new FlowRow([.. t.Columns.Select(c => Header(c.Label, c.Align, Middle))], true));
        for (int r = 0; r < t.Rows.Count; r++)
        {
            var row = t.Rows[r];
            int top = row.Kind switch { "total" => Middle, "subtotal" => Light, _ => 0 };
            int bottom = r == t.Rows.Count - 1 ? Heavy : 0;
            var cells = new List<FlowCell>();
            int column = 0;
            foreach (var cell in row.Cells)
            {
                var style = cell.Style;
                int span = Math.Clamp(cell.Span, 1, Math.Max(1, n - column));
                List<Run> runs = [Text(cell.Text, new TextStyle(style?.Bold == true || row.Kind is "group" or "total" or "subtotal", style?.Italic == true, Color: Hex(style?.Color)))];
                if (style?.Bar is double bar)
                {
                    int filled = (int)Math.Round(Math.Clamp(bar, 0, 1) * 12);
                    runs.Insert(0, Text(new string('█', filled), new TextStyle(Color: "6AABF1", Size: 14)));
                    runs.Insert(1, Text(new string('█', 12 - filled), new TextStyle(Color: "E6EBF2", Size: 14)));
                    runs.Insert(2, Text("\u00A0", new TextStyle(Size: 14)));
                }

                string align = style?.Align ?? (column < n ? t.Columns[column].Align : "left");
                cells.Add(new FlowCell([new Para("TableText", runs) { Align = align }], top, bottom, span, Hex(style?.Background)));
                column += span;
            }

            for (; column < n; column++)
            {
                cells.Add(new FlowCell([new Para("TableText", [])], top, bottom));
            }

            rows.Add(new FlowRow(cells, false));
        }

        body.Add(new TableFlow(ColumnWidths(t), rows));
        foreach (string note in (t.Notes ?? []).Concat(t.Source is { } source ? [$"{words.Source}: {source}"] : []))
        {
            body.Add(new Para("TableNote", [Text(note)]));
        }

        body.Add(new Para("AfterTable", []));
    }

    /// <summary>Column widths in twips from the longest text in each column, shrunk to fit the page when needed.</summary>
    private List<int> ColumnWidths(DocTable t)
    {
        int n = t.Columns.Count;
        var chars = t.Columns.Select(c => c.Label.Length * 1.1).ToList();
        foreach (var row in t.Rows)
        {
            int column = 0;
            foreach (var cell in row.Cells)
            {
                if (cell.Span <= 1 && column < n)
                {
                    chars[column] = Math.Max(chars[column], cell.Text.Length + (cell.Style?.Bar is not null ? 15 : 0));
                }

                column += Math.Max(1, cell.Span);
            }
        }

        // about a tenth of an inch per character at table size, plus the cell margins
        double perChar = o.Size * 0.9 * 10.5;
        var widths = chars.Select(c => Math.Max(c, 3) * perChar + 300).ToList();
        double available = TextWidth(o), total = widths.Sum();
        if (o.WideTables && total < available)
        {
            widths[0] += available - total;
            total = available;
        }

        return [.. widths.Select(w => (int)(total > available ? w * available / total : w))];
    }

    private static string? Hex(string? color)
        => color is not null && color.StartsWith('#') && color[1..].All(char.IsAsciiHexDigit)
            ? color.Length == 7 ? color[1..].ToUpperInvariant() : color.Length == 4 ? string.Concat(color[1..].Select(c => $"{c}{c}")).ToUpperInvariant() : null
            : null;

    // ----- inlines -----

    private List<Run> Inlines(IEnumerable<DocInline> inlines, TextStyle? style = null)
    {
        style ??= TextStyle.Plain;
        var runs = new List<Run>();
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case DocText t:
                    runs.Add(Text(t.Text.Replace('\n', ' '), style));
                    break;
                case DocStrong s:
                    runs.AddRange(Inlines(s.Inlines, style with { Bold = true }));
                    break;
                case DocEmphasis e:
                    runs.AddRange(Inlines(e.Inlines, style with { Italic = true }));
                    break;
                case DocInlineCode c:
                    runs.Add(Text(c.Code, style with { Code = true }));
                    break;
                case DocLink l:
                    runs.AddRange(Inlines(l.Inlines, style with { Url = l.Url }));
                    break;
                case DocInlineMath m:
                    runs.Add(Formula(m.Math, display: false));
                    break;
                case DocRef r:
                    var target = numbers.Labels[r.Label];
                    runs.Add(Text(target.Text, style with { Anchor = Bookmark(target.Anchor) }));
                    break;
                case DocCites c:
                    var (cited, note) = typeset.Cite(c);
                    if (note)
                    {
                        // a note's number touches the word before it, and the whole note need not look like a link
                        if (runs.LastOrDefault() is TextRun word)
                        {
                            runs[^1] = word with { Text = word.Text.TrimEnd(' ') };
                        }

                        Note(runs, [new Para("FootnoteText", [.. cited.Select(r => Rich(r) is TextRun run ? run with { Style = run.Style with { Anchor = null, Color = null } } : Rich(r))])], style);
                    }
                    else
                    {
                        runs.AddRange(cited.Select(r => Rich(r) is TextRun run ? run with { Style = run.Style with { Bold = style.Bold || r.Bold, Italic = style.Italic || r.Italic } } : Rich(r)));
                    }

                    break;
                case DocFootnote f:
                    bool inner = inNote;
                    inNote = true;
                    Para[] note2 = [.. f.Blocks.Select(b => new Para("FootnoteText", Inlines(b is DocParagraph p ? p.Inlines : [new DocText(Content.PlainText([b]))])))];
                    inNote = inner;
                    Note(runs, note2, style);
                    break;
            }
        }

        return runs;
    }

    /// <summary>Adds a footnote; one inside a footnote, which word processors do not have, goes in brackets.</summary>
    private void Note(List<Run> runs, IReadOnlyList<Para> note, TextStyle style)
    {
        if (inNote)
        {
            runs.Add(Text(" (", style));
            runs.AddRange(note.SelectMany(p => p.Runs));
            runs.Add(Text(")", style));
        }
        else
        {
            runs.Add(new NoteRun(note));
        }
    }

    private Run Rich(RichText r) => new TextRun(r.Text, new TextStyle(r.Bold, r.Italic, Super: r.Super, Color: r.Color?.TrimStart('#').ToUpperInvariant(),
        Url: r.Url, Anchor: r.Url is null && r.Key is not null ? Bookmark("bib-" + r.Key) : null));

    /// <summary>A picture, and what it shows when it is a chart that stays one.</summary>
    private Run Chart(DocImage image)
        => Picture(image.Picture) is PictureRun picture && !o.ChartPictures && image.Chart is { } chart ? picture with { Chart = ChartPlot.Read(chart) } : Picture(image.Picture);

    private Run Picture(SinewPicture picture)
    {
        if (picture.Mime != SinewPicture.Svg)
        {
            return Fitted(new PictureRun(picture.Data, picture.Mime, picture.Width * 0.75, picture.Height * 0.75, picture.Alt ?? ""));
        }

        return pictures.Of(picture) is { } copy
            ? Fitted(new PictureRun(copy.Png, "image/png", picture.Width * 0.75, picture.Height * 0.75, picture.Alt ?? "", Svg: copy.Svg))
            : Text($"[picture: {picture.Alt ?? "SVG"}]", new TextStyle(Italic: true));
    }

    /// <summary>The picture no wider than the text and no higher than most of a page.</summary>
    private PictureRun Fitted(PictureRun picture)
    {
        double width = picture.Width > 0 ? picture.Width : 300;
        double height = picture.Height > 0 ? picture.Height : width * 0.6;
        double scale = Math.Min(1, Math.Min(TextWidth(o) / 20.0 / width, (o.PaperSize().Height - 2 * o.Margin) * 72 / 25.4 * 0.85 / height));
        return picture with { Width = width * scale, Height = height * scale, Descent = picture.Descent * scale };
    }
}

/// <summary>What the Word formats write alike.</summary>
public static class Word
{
    /// <summary>A formula with its number at the right, as a line with tabs, for formulas that are pictures or text.</summary>
    public static Para Line(EquationFlow e, Options o)
    {
        int width = FlowBuilder.TextWidth(o);
        var runs = new List<Run> { new TextRun("\t", TextStyle.Plain), e.Formula };
        if (e.Number is not null)
        {
            runs.Add(new TextRun("\t" + e.Number, TextStyle.Plain));
        }

        return new Para("Equation", e.Anchor is null ? runs : [new BookmarkRun(e.Anchor, runs)]) { Tabs = [(width / 2, "center"), (width, "right")] };
    }

    /// <summary>The field that keeps a contents list up to date, or null for one that stays as written.</summary>
    public static string? ContentsField(ContentsFlow contents, Prepared doc)
    {
        // Word tells figures from listings only by their captions' style
        bool mixed = contents.Kind == DocListOf.Listings || (contents.Kind == DocListOf.Figures && doc.Numbers.Listed(doc.Blocks, DocListOf.Listings).Any());
        return contents.Entries.Count == 0 || mixed ? null
            : contents.Kind == "sections" ? "TOC \\o \"1-3\" \\h \\z \\u"
            : $"TOC \\h \\z \\t \"{(contents.Kind == DocListOf.Tables ? "Table Caption" : "caption")},1\"";
    }

    /// <summary>A contents list's title and entries as paragraphs; the entries link to what they name.</summary>
    public static List<Para> Entries(ContentsFlow contents) =>
    [
        new Para("TOCHeading", [new TextRun(contents.Title, TextStyle.Plain)]),
        .. contents.Entries.Select(e => new Para(contents.Kind == "sections" ? $"TOC{e.Level}" : "TableofFigures",
            [.. e.Text.Select(r => r is TextRun t ? t with { Style = t.Style with { Url = null, Anchor = e.Anchor } } : r)])),
    ];

    /// <summary>How far a list's text is set in, in twips.</summary>
    public static int ListIndent(ListPlace place) => (place.Ordered ? 400 : 360) * (place.Depth + 1);

    /// <summary>The bullet of a list as deep as this.</summary>
    public static char Bullet(int depth) => "•–▪"[depth % 3];

    /// <summary>The number Windows gives a language (British English for one not listed), for the formats that name languages by it.</summary>
    public static int LanguageId(string lang) => lang switch
    {
        "pl" => 1045, "de" => 1031, "fr" => 1036, "es" => 3082, "it" => 1040, "pt" => 2070, "nl" => 1043, "cs" => 1029, "sk" => 1051, "sv" => 1053, "da" => 1030,
        "nb" or "no" => 1044, "fi" => 1035, "hu" => 1038, "ro" => 1048, "hr" => 1050, "sl" => 1060, "uk" => 1058, "ru" => 1049, "lt" => 1063, "lv" => 1062, "et" => 1061,
        "bg" => 1026, "el" => 1032, "tr" => 1055, "ja" => 1041, "zh" => 2052, "ko" => 1042, _ => 2057,
    };
}

/// <summary>Lengths word processors count in.</summary>
public static class Units
{
    public const double TwipsPerMm = 1440 / 25.4;

    /// <summary>The space between text columns, in twips.</summary>
    public const int ColumnGap = 567;

    public static int Twips(double mm) => (int)Math.Round(mm * TwipsPerMm);
}
