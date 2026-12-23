using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document as a .doc file, the binary format of Word 97 to 2003, following Microsoft's published
/// description of it ([MS-DOC]): the text in one piece, tables of how its characters and paragraphs are formatted,
/// styles, lists, footnotes, fields for links and page numbers, bookmarks, and pictures. Formulas are pictures.
/// </summary>
public sealed class DocWriter
{
    /// <summary>Where the text starts: after the header, on a page of its own.</summary>
    private const int TextStart = 0x800;

    /// <summary>The first styles have fixed places: Normal, nine headings, the default font and four Word keeps.</summary>
    private const int FixedStyles = 15;

    private const ushort NoStyle = 0xFFF;

    private readonly Prepared doc;
    private readonly Options o;
    private readonly Dictionary<string, StyleDef> styles = new(StringComparer.Ordinal);
    private readonly List<StyleDef?> order = [];
    private readonly List<string> fonts = [];
    private readonly Story text = new();
    private readonly Story footnotes = new();
    private readonly Story headers = new();
    private readonly Bytes data = new();
    private readonly List<(string Name, int Start, int End)> bookmarks = [];
    private readonly List<(int Mark, int Note)> notes = [];
    private readonly List<int> headerStarts = [];
    private readonly List<(int End, byte[] Properties)> sections = [];
    private readonly SortedDictionary<int, bool> lists = [];
    private int pictures;

    private DocWriter(Prepared doc)
    {
        this.doc = doc;
        o = doc.Options;
        var all = StyleSheet.For(o);
        foreach (var style in all)
        {
            styles[style.Id] = style;
        }

        order.AddRange(Enumerable.Repeat<StyleDef?>(null, FixedStyles));
        order[0] = styles["Normal"];
        for (int i = 1; i <= 6; i++)
        {
            order[i] = styles[$"Heading{i}"];
        }

        order.AddRange(all.Where(s => !order.Contains(s)));
        fonts.AddRange([StyleSheet.BodyFont(o), StyleSheet.CodeFont, "Symbol"]);
    }

    public static byte[] Write(Prepared doc)
    {
        var w = new DocWriter(doc);
        w.Body(FlowBuilder.Build(doc, _ => false));
        return w.File();
    }

    private int StyleNumber(string id) => order.IndexOf(styles[id]);

    /// <summary>One of the texts of the file (the document, its footnotes, its headers) with its formatting.</summary>
    private sealed class Story
    {
        public StringBuilder Text { get; } = new();

        /// <summary>Where each run of characters ends, and how it differs from its paragraph's style.</summary>
        public List<(int End, byte[] Properties)> Runs { get; } = [];

        /// <summary>Where each paragraph ends, its style and how it differs from it.</summary>
        public List<(int End, int Style, byte[] Properties)> Paragraphs { get; } = [];

        public List<(int At, byte Kind, byte Type)> Fields { get; } = [];

        public int Length => Text.Length;

        public void Add(string text, byte[] properties)
        {
            if (text.Length > 0)
            {
                Text.Append(text);
                Runs.Add((Text.Length, properties));
            }
        }

        public void End(char mark, int style, byte[] properties, byte[]? run = null)
        {
            Add(mark.ToString(), run ?? []);
            Paragraphs.Add((Text.Length, style, properties));
        }
    }

    // ----- the document -----

    private void Body(IReadOnlyList<Flow> flow)
    {
        if (flow.Any(f => f is TitlePageEnd))
        {
            headerStarts.AddRange(Enumerable.Repeat(0, 6 + 6)); // Word's own separators, and a title page without a header
        }
        else
        {
            headerStarts.AddRange(Enumerable.Repeat(0, 6));
        }

        Headers();
        foreach (var block in flow)
        {
            switch (block)
            {
                case Para p:
                    Paragraph(text, p);
                    break;
                case EquationFlow e:
                    Paragraph(text, Word.Line(e, o));
                    break;
                case TableFlow t:
                    Table(t);
                    break;
                case ContentsFlow c:
                    Contents(c);
                    break;
                case TitlePageEnd:
                    text.End('\f', 0, []);
                    sections.Add((text.Length, Section(titlePage: true)));
                    break;
            }
        }

        if (text.Length == 0 || text.Text[^1] != '\r')
        {
            text.End('\r', 0, []);
        }

        sections.Add((text.Length, Section(titlePage: false)));
    }

    /// <summary>The header and footer of the pages with text: six texts, most of them empty.</summary>
    private void Headers()
    {
        void Close()
        {
            if (headers.Length > headerStarts[^1])
            {
                headers.End('\r', 0, []); // each ends with a paragraph that is not shown
            }
        }

        headerStarts.Add(headers.Length); // the header of even pages
        headerStarts.Add(headers.Length); // the header
        if (o.Header is { } header)
        {
            Paragraph(headers, new Para("Header", [new TextRun(header, TextStyle.Plain)]));
            Close();
        }

        headerStarts.Add(headers.Length); // the footer of even pages
        headerStarts.Add(headers.Length); // the footer
        if (o.Footer is not null || o.PageNumbers)
        {
            bool both = o.Footer is not null && o.PageNumbers;
            var place = new Para("Footer", []) { Align = both ? "left" : null, Tabs = both ? [(Units.Twips(o.PaperSize().Width - 2 * o.Margin), "right")] : [] };
            headers.Add(Clean(o.Footer ?? "") + (both ? "\t" : ""), []);
            if (o.PageNumbers)
            {
                Field(headers, "PAGE", 33, () => headers.Add("1", []));
            }

            headers.End('\r', StyleNumber("Footer"), Properties(place));
            Close();
        }

        headerStarts.Add(headers.Length); // the first page's header and footer
        headerStarts.Add(headers.Length);
        headerStarts.Add(headers.Length);
        if (headers.Length > 0)
        {
            headers.End('\r', 0, []);
        }
    }

    private byte[] Section(bool titlePage)
    {
        var (w, h) = o.PaperSize();
        ushort margin = (ushort)Units.Twips(o.Margin);
        var p = new Bytes().Sprm(0x3009, (byte)2).Sprm(0x301D, (byte)(o.Landscape ? 2 : 1)).Sprm(0xB01F, (ushort)Units.Twips(w)).Sprm(0xB020, (ushort)Units.Twips(h))
            .Sprm(0xB021, margin).Sprm(0xB022, margin).Sprm(0x9023, margin).Sprm(0x9024, margin).Sprm(0xB017, (ushort)(margin / 2)).Sprm(0xB018, (ushort)(margin / 2));
        if (titlePage)
        {
            p.Sprm(0x301A, (byte)1); // centred between the top and the bottom
        }
        else
        {
            if (o.Columns > 1)
            {
                p.Sprm(0x500B, (ushort)(o.Columns - 1)).Sprm(0x900C, (ushort)Units.ColumnGap);
            }

            if (o.Template == "letter" && o.Header is not null)
            {
                p.Sprm(0x300A, (byte)1);
            }
        }

        return p.ToArray();
    }

    private void Paragraph(Story story, Para p, char end = '\r', bool inTable = false)
    {
        Runs(story, p.Runs);
        if (p.PageBreak)
        {
            story.Add("\f", []);
        }

        var properties = Properties(p);
        story.End(end, StyleNumber(p.Style), inTable ? new Bytes().Sprm(0x2416, (byte)1).Sprm(0x6649, 1u).Add(properties).ToArray() : properties);
    }

    /// <summary>How a paragraph differs from its style.</summary>
    private byte[] Properties(Para p)
    {
        var b = new Bytes();
        if (p.Align is { } align)
        {
            Align(b, align);
        }

        if (p.KeepNext)
        {
            b.Sprm(0x2406, (byte)1);
        }

        if (p.List is { } place)
        {
            if (place.Marker)
            {
                lists[place.List] = place.Ordered;
                b.Sprm(0x260A, (byte)place.Depth).Sprm(0x460B, (ushort)(lists.Keys.ToList().IndexOf(place.List) + 1));
            }
            else
            {
                b.Sprm(0x840F, (ushort)Word.ListIndent(place)).Sprm(0x845E, (ushort)Word.ListIndent(place));
            }
        }

        if (p.Rule)
        {
            b.Sprm(0x6426, Border80(12, 1)).SprmBlock(0xC650, Border(StyleSheet.Ink, 12, 1));
        }

        if (p.Tabs.Count > 0)
        {
            b.SprmBlock(0xC60D, Tabs(p.Tabs));
        }

        if (p.Before is int before)
        {
            b.Sprm(0xA413, (ushort)before);
        }

        if (p.After is int after)
        {
            b.Sprm(0xA414, (ushort)after);
        }

        return b.ToArray();
    }

    private static void Align(Bytes b, string align)
    {
        byte jc = align switch { "center" => 1, "right" => 2, "both" => 3, _ => 0 };
        b.Sprm(0x2403, jc).Sprm(0x2461, jc);
    }

    private static byte[] Tabs(IReadOnlyList<(int Position, string Align)> tabs)
    {
        var b = new Bytes().U8(0).U8((byte)tabs.Count);
        foreach (var (position, _) in tabs)
        {
            b.U16((ushort)position);
        }

        foreach (var (_, align) in tabs)
        {
            b.U8((byte)(align switch { "center" => 1, "right" => 2, _ => 0 }));
        }

        return b.ToArray();
    }

    /// <summary>A border as Word 97 has it (black), and as later versions do (in any colour).</summary>
    private static uint Border80(int eighths, int space) => (uint)(eighths | (1 << 8) | (1 << 16) | (space << 24));

    private static byte[] Border(string color, int eighths, int space) => new Bytes().Add(Color(color)).U8((byte)eighths).U8(1).U8((byte)space).U8(0).ToArray();

    private static byte[] Color(string rgb) => [Convert.ToByte(rgb[..2], 16), Convert.ToByte(rgb[2..4], 16), Convert.ToByte(rgb[4..], 16), 0];

    /// <summary>A plain background.</summary>
    private static byte[] Shade(string rgb) => [0, 0, 0, 0xFF, .. Color(rgb), 0, 0];

    private void Contents(ContentsFlow c)
    {
        var paragraphs = Word.Entries(c);
        string? field = Word.ContentsField(c, doc);
        Paragraph(text, paragraphs[0]);
        for (int i = 1; i < paragraphs.Count; i++)
        {
            if (i == 1 && field is not null)
            {
                Begin(text, field, 13);
            }

            Runs(text, paragraphs[i].Runs);
            if (i == paragraphs.Count - 1 && field is not null)
            {
                Finish(text);
            }

            text.End('\r', StyleNumber(paragraphs[i].Style), []);
        }
    }

    private void Table(TableFlow t)
    {
        if (t.Widths.Count > 63)
        {
            throw new SinewPluginException($"a table has {t.Widths.Count} columns, and Word tables have at most 63; save it as .xlsx or choose the columns to show");
        }

        foreach (var row in t.Rows)
        {
            foreach (var cell in row.Cells)
            {
                for (int i = 0; i < cell.Content.Count; i++)
                {
                    Paragraph(text, cell.Content[i], i == cell.Content.Count - 1 ? '\u0007' : '\r', inTable: true);
                }
            }

            // the row's own formatting is on the mark that ends it
            const int Gap = 113;
            var edges = new Bytes().U8((byte)row.Cells.Count).U16(unchecked((ushort)(t.Plain ? -Gap : 0)));
            int column = 0, right = t.Plain ? -Gap : 0;
            var cells = new Bytes();
            foreach (var cell in row.Cells)
            {
                int width = t.Widths.Skip(column).Take(cell.Span).Sum();
                column += cell.Span;
                right += width;
                edges.U16((ushort)right);
                cells.U16(0).U16((ushort)width).U32(cell.Top > 0 ? Border80(cell.Top, 0) : 0).U32(0).U32(cell.Bottom > 0 ? Border80(cell.Bottom, 0) : 0).U32(0);
            }

            var definition = edges.Add(cells.ToArray()).ToArray();
            var b = new Bytes().Sprm(0x2416, (byte)1).Sprm(0x2417, (byte)1).Sprm(0x6649, 1u);
            if (!t.Plain)
            {
                b.Sprm(0x5400, (ushort)1).Sprm(0x548A, (ushort)1);
            }

            b.Sprm(0x9602, (ushort)Gap).Sprm(0x3403, (byte)1).Sprm(0x3466, (byte)1);
            if (row.Header)
            {
                b.Sprm(0x3404, (byte)1);
            }

            b.U16(0xD608).U16((ushort)(definition.Length + 1)).Add(definition);
            if (row.Cells.Any(c => c.Fill is not null))
            {
                for (int from = 0; from < row.Cells.Count; from += 22)
                {
                    var part = row.Cells.Skip(from).Take(22);
                    b.SprmBlock(from switch { 0 => 0xD612, 22 => 0xD616, _ => 0xD60C }, [.. part.SelectMany(c => c.Fill is { } fill ? Shade(fill) : [0, 0, 0, 0xFF, 0, 0, 0, 0xFF, 0, 0])]);
                }
            }

            text.End('\u0007', 0, b.ToArray());
        }
    }

    // ----- runs -----

    private void Runs(Story story, IEnumerable<Run> runs, bool super = false)
    {
        foreach (var run in runs)
        {
            switch (run)
            {
                case TextRun t:
                    byte[] format = Format(t.Style);
                    string code = t.Style.Url is { } url ? $"HYPERLINK \"{url.Replace("\"", "%22", StringComparison.Ordinal)}\"" : t.Style.Anchor is { } anchor ? $"HYPERLINK \\l \"{anchor}\"" : "";
                    if (code.Length > 0)
                    {
                        Field(story, code, 88, () => story.Add(Clean(t.Text), format));
                    }
                    else
                    {
                        story.Add(Clean(t.Text), format);
                    }

                    break;
                case PictureRun p:
                    var place = new Bytes().Sprm(0x6A03, (uint)Picture(p)).Sprm(0x0855, (byte)1);
                    if (p.Descent > 0)
                    {
                        place.Sprm(0x4845, unchecked((ushort)(short)-(int)Math.Round(p.Descent * 2)));
                    }

                    story.Add("\u0001", place.ToArray());
                    break;
                case BookmarkRun b:
                    int start = story.Length;
                    Runs(story, b.Runs);
                    if (story == text)
                    {
                        bookmarks.Add((b.Name, start, story.Length));
                    }

                    break;
                case NoteRun n when story == text:
                    byte[] mark = new Bytes().Sprm(0x4A30, (ushort)StyleNumber("FootnoteReference")).Sprm(0x2A48, (byte)1).Sprm(0x0855, (byte)1).ToArray();
                    notes.Add((text.Length, footnotes.Length));
                    text.Add("\u0002", mark);
                    for (int i = 0; i < n.Paragraphs.Count; i++)
                    {
                        if (i == 0)
                        {
                            footnotes.Add("\u0002", mark);
                            footnotes.Add(" ", []);
                        }

                        Paragraph(footnotes, n.Paragraphs[i]);
                    }

                    break;
            }
        }
    }

    /// <summary>Text with the characters Word has its own meaning for taken out.</summary>
    private static string Clean(string text) => string.Concat(text.Replace('\n', '\u000B').Where(c => c is >= ' ' or '\t' or '\u000B'));

    private byte[] Format(TextStyle s)
    {
        var b = new Bytes();
        if (s.Url is not null || s.Code)
        {
            var style = styles[s.Url is not null ? "Hyperlink" : "InlineCode"];
            b.Sprm(0x4A30, (ushort)StyleNumber(style.Id));
        }

        if (s.Bold)
        {
            b.Sprm(0x0835, (byte)1);
        }

        if (s.Italic)
        {
            b.Sprm(0x0836, (byte)1);
        }

        if (s.Color is { } color)
        {
            b.U16(0x6870).Add(Color(color));
        }

        if (s.Size is int size)
        {
            b.Sprm(0x4A43, (ushort)size);
        }

        return (s.Super ? b.Sprm(0x2A48, (byte)1) : b).ToArray();
    }

    private static readonly byte[] Special = new Bytes().Sprm(0x0855, (byte)1).ToArray();

    private static void Begin(Story story, string code, byte type)
    {
        story.Fields.Add((story.Length, 0x13, type));
        story.Add("\u0013", Special);
        story.Add(" " + code + " ", []);
        story.Fields.Add((story.Length, 0x14, 0xFF));
        story.Add("\u0014", Special);
    }

    private static void Finish(Story story)
    {
        story.Fields.Add((story.Length, 0x15, 0x80)); // it has a result
        story.Add("\u0015", Special);
    }

    private static void Field(Story story, string code, byte type, Action result)
    {
        Begin(story, code, type);
        result();
        Finish(story);
    }

    /// <summary>Puts a picture among the file's data and returns where.</summary>
    private int Picture(PictureRun p)
    {
        int at = data.Length;
        int shape = 1025 + ++pictures;
        byte[] name = [.. Encoding.Unicode.GetBytes(p.Alt), 0, 0];

        // the shape: a picture frame showing the first picture, with its alternative text
        var frame = Record(0x2, 75, 0xF00A, new Bytes().U32((uint)shape).U32(0x0A00).ToArray());
        var properties = Record(0x3, 2, 0xF00B, new Bytes().U16(0x4104).U32(1).U16(0xC381).U32((uint)name.Length).Add(name).ToArray());
        var anchor = Record(0x0, 0, 0xF010, new Bytes().U32(0x80000000).ToArray());
        var container = Record(0xF, 0, 0xF004, [.. frame, .. properties, .. anchor]);

        bool jpeg = p.Mime == "image/jpeg";
        byte[] id = SHA256.HashData(p.Data)[..16];
        var blip = jpeg ? Record(0x0, 0x46A, 0xF01D, [.. id, 0xFF, .. p.Data]) : Record(0x0, 0x6E0, 0xF01E, [.. id, 0xFF, .. p.Data]);
        byte kind = (byte)(jpeg ? 5 : 6);
        var entry = Record(0x2, kind, 0xF007, [.. new Bytes().U8(kind).U8(kind).Add(id).U16(0xFF).U32((uint)blip.Length).U32(1).U32(0).U32(0).ToArray(), .. blip]);

        data.U32((uint)(68 + container.Length + entry.Length)).U16(68).U16(0x64).Add(new byte[6]).Add(new byte[14])
            .U16((ushort)Math.Clamp((int)Math.Round(p.Width * 20), 1, 31680)).U16((ushort)Math.Clamp((int)Math.Round(p.Height * 20), 1, 31680)).U16(1000).U16(1000)
            .Add(new byte[8 + 2 + 16 + 4 + 2]).Add(container).Add(entry);
        return at;
    }

    private static byte[] Record(int version, int instance, int type, byte[] content)
        => new Bytes().U16((ushort)(version | (instance << 4))).U16((ushort)type).U32((uint)content.Length).Add(content).ToArray();

    // ----- the file -----

    private byte[] File()
    {
        if (footnotes.Length > 0)
        {
            footnotes.End('\r', 0, []);
        }

        int ccpText = text.Length, ccpNotes = footnotes.Length, ccpHeaders = headers.Length;
        List<Story> stories = [text, footnotes, headers];
        if (ccpNotes + ccpHeaders > 0)
        {
            var last = new Story();
            last.End('\r', 0, []);
            stories.Add(last);
        }

        string all = string.Concat(stories.Select(s => s.Text));
        var file = new Bytes().Add(new byte[TextStart]).Add(Encoding.Unicode.GetBytes(all));
        int textEnd = file.Length;
        var table = new Bytes();
        var places = new (int At, int Length)[93];
        void Place(int index, byte[] content)
        {
            table.Align(2);
            places[index] = (table.Length, content.Length);
            table.Add(content);
        }

        // where in the file each character run and paragraph ends
        var runs = new List<(int End, byte[] Properties)>();
        var paragraphs = new List<(int End, int Style, byte[] Properties)>();
        int offset = 0;
        foreach (var story in stories)
        {
            runs.AddRange(story.Runs.Select(r => (TextStart + (offset + r.End) * 2, r.Properties)));
            paragraphs.AddRange(story.Paragraphs.Select(p => (TextStart + (offset + p.End) * 2, p.Style, p.Properties)));
            offset += story.Length;
        }

        Place(1, Styles());
        Place(12, CharacterPages(file, runs));
        Place(13, ParagraphPages(file, paragraphs));

        var starts = new List<int> { 0 };
        var descriptions = new Bytes();
        foreach (var (end, properties) in sections)
        {
            file.Align(2);
            descriptions.U16(0).U32((uint)file.Length).U16(0).U32(0xFFFFFFFF);
            file.U16((ushort)properties.Length).Add(properties);
            starts.Add(end);
        }

        Place(6, Plc(starts, descriptions.ToArray()));
        Place(15, Fonts());
        if (notes.Count > 0)
        {
            Place(2, Plc([.. notes.Select(n => n.Mark), ccpText], [.. notes.SelectMany(_ => new byte[] { 1, 0 })]));
            Place(3, Plc([.. notes.Select(n => n.Note), ccpNotes - 1, ccpNotes + 2], []));
        }

        if (ccpHeaders > 0)
        {
            Place(11, Plc([.. headerStarts, ccpHeaders + 2], []));
        }

        foreach (var (story, index) in new[] { (text, 16), (headers, 17), (footnotes, 18) })
        {
            if (story.Fields.Count > 0)
            {
                Place(index, Plc([.. story.Fields.Select(f => f.At), story.Length], [.. story.Fields.SelectMany(f => new[] { f.Kind, f.Type })]));
            }
        }

        if (bookmarks.Count > 0)
        {
            var byStart = bookmarks.OrderBy(b => b.Start).ToList();
            var ends = byStart.Select((b, i) => (b.End, Index: i)).OrderBy(b => b.End).ToList();
            var names = new Bytes().U16(0xFFFF).U16((ushort)byStart.Count).U16(0);
            byStart.ForEach(b => names.U16((ushort)b.Name.Length).Add(Encoding.Unicode.GetBytes(b.Name)));
            Place(21, names.ToArray());
            Place(22, Plc([.. byStart.Select(b => b.Start), all.Length], [.. byStart.SelectMany((_, i) => new Bytes().U16((ushort)ends.FindIndex(e => e.Index == i)).U16(0).ToArray())]));
            Place(23, Plc([.. ends.Select(e => e.End), all.Length], []));
        }

        if (lists.Count > 0)
        {
            Lists(table, places);
        }

        // the document's settings: footnotes at the bottom of the page, numbered from 1, and a tab every half inch
        var settings = new byte[500];
        settings[0] = 0x22;
        settings[2] = 0x04;
        BinaryPrimitives.WriteUInt16LittleEndian(settings.AsSpan(10), 720);
        BinaryPrimitives.WriteUInt16LittleEndian(settings.AsSpan(14), 360);
        Place(31, settings);

        // the text is one piece, two bytes a character
        var pieces = new Bytes().U8(2).U32(16).U32(0).U32((uint)all.Length).U16(0).U32(TextStart).U16(0);
        Place(33, pieces.ToArray());

        file.Align(512);
        var header = file.Span;
        void U16(int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(file.Span[at..], (ushort)value);
        void U32(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.Span[at..], value);
        U16(0, 0xA5EC);
        U16(2, 0xC1);
        U16(6, Word.LanguageId(o.Lang));
        U16(10, 0x1200 | (pictures > 0 ? 0x8 : 0)); // the tables are in 1Table, the text has two bytes a character
        U16(12, 0xBF);
        U32(24, TextStart);
        U32(28, textEnd);
        U16(32, 14);
        U16(60, Word.LanguageId(o.Lang));
        U16(62, 22);
        U32(64, file.Length);
        U32(64 + 3 * 4, ccpText);
        U32(64 + 4 * 4, ccpNotes);
        U32(64 + 5 * 4, ccpHeaders);
        U16(152, 93);
        for (int i = 0; i < places.Length; i++)
        {
            U32(154 + i * 8, places[i].At);
            U32(158 + i * 8, places[i].Length);
        }

        List<(string, byte[])> streams = [("WordDocument", file.ToArray()), ("1Table", table.ToArray()), ("\u0005SummaryInformation", Summary()), ("\u0001CompObj", ObjectKind())];
        if (data.Length > 0)
        {
            streams.Add(("Data", data.ToArray()));
        }

        return CompoundFile.Write(new Guid("00020906-0000-0000-C000-000000000046"), streams);
    }

    /// <summary>Positions followed by what is at each, the way the format writes most of its tables.</summary>
    private static byte[] Plc(IEnumerable<int> positions, byte[] items)
    {
        var b = new Bytes();
        foreach (int position in positions)
        {
            b.U32((uint)position);
        }

        return b.Add(items).ToArray();
    }

    /// <summary>
    /// The formatting of the characters, in pages of 512 bytes: the ends of the runs grow from the page's start,
    /// their properties from its end.
    /// </summary>
    private static byte[] CharacterPages(Bytes file, List<(int End, byte[] Properties)> runs)
        => Pages(file, runs, itemSize: 1, r => r.End, r => r.Properties.Length == 0 ? [] : [(byte)r.Properties.Length, .. r.Properties]);

    private byte[] ParagraphPages(Bytes file, List<(int End, int Style, byte[] Properties)> paragraphs)
        => Pages(file, paragraphs, itemSize: 13, p => p.End, p =>
        {
            byte[] properties = p.Properties;
            if (properties.Length > 440)
            {
                // the definition of a wide table's row goes among the data instead
                int at = data.Length;
                data.U16((ushort)properties.Length).Add(properties);
                properties = new Bytes().Sprm(0x6646, (uint)at).ToArray();
            }

            byte[] content = [.. BitConverter.GetBytes((ushort)p.Style), .. properties];
            return content.Length % 2 == 1 ? [(byte)((content.Length + 1) / 2), .. content] : [0, (byte)(content.Length / 2), .. content];
        });

    private static byte[] Pages<T>(Bytes file, List<T> items, int itemSize, Func<T, int> end, Func<T, byte[]> content)
    {
        file.Align(512);
        var firsts = new List<int>();
        var numbers = new Bytes();
        int from = TextStart, at = 0;
        while (at < items.Count)
        {
            var page = new byte[512];
            var known = new Dictionary<string, int>(StringComparer.Ordinal); // the same properties are written once a page
            var ends = new List<int>();
            var offsets = new List<byte>();
            int free = 511;
            while (at < items.Count)
            {
                byte[] properties = content(items[at]);
                string key = Convert.ToHexString(properties);
                int place = 0;
                int count = ends.Count + 1;
                int top = 4 * (count + 1) + itemSize * count;
                if (properties.Length > 0 && !known.TryGetValue(key, out place))
                {
                    place = (free - properties.Length) & ~1;
                }

                if (top > (properties.Length > 0 ? Math.Min(place, free) : free) || count > 255)
                {
                    break;
                }

                if (properties.Length > 0 && known.TryAdd(key, place))
                {
                    properties.CopyTo(page, place);
                    free = place;
                }

                ends.Add(end(items[at]));
                offsets.Add((byte)(place / 2));
                at++;
            }

            BinaryPrimitives.WriteInt32LittleEndian(page, from);
            for (int i = 0; i < ends.Count; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(4 + i * 4), ends[i]);
                page[4 * (ends.Count + 1) + i * itemSize] = offsets[i];
            }

            page[511] = (byte)ends.Count;
            firsts.Add(from);
            numbers.U32((uint)(file.Length / 512));
            file.Add(page);
            from = ends[^1];
        }

        return Plc([.. firsts, from], numbers.ToArray());
    }

    private byte[] Styles()
    {
        var b = new Bytes().U16(18).U16((ushort)order.Count).U16(10).U16(1).U16(0x5B).U16(FixedStyles).U16(0).U16(0).U16(0).U16(0);
        for (int i = 0; i < order.Count; i++)
        {
            byte[] style = i == 10 ? Style(new StyleDef("", "Default Paragraph Font") { BasedOn = null, Character = true }, 10) : order[i] is { } known ? Style(known, i) : [];
            b.U16((ushort)style.Length).Add(style);
        }

        return b.ToArray();
    }

    private byte[] Style(StyleDef s, int index)
    {
        // the numbers Word knows its own styles by
        int known = s.Name switch
        {
            "Normal" => 0, "toc 1" => 19, "toc 2" => 20, "toc 3" => 21, "footnote text" => 29, "header" => 31, "footer" => 32, "caption" => 34, "table of figures" => 35,
            "footnote reference" => 38, "Title" => 62, "Subtitle" => 74, "Hyperlink" => 85, "Default Paragraph Font" => 65,
            var name when name.StartsWith("heading ", StringComparison.Ordinal) => name[^1] - '0',
            _ => 0xFFE,
        };
        int based = s.BasedOn is { } id ? StyleNumber(id) : s.Character && index != 10 ? 10 : NoStyle;
        int next = s.Next is { } after ? StyleNumber(after) : index;
        var b = new Bytes().U16((ushort)known).U16((ushort)((s.Character ? 2 : 1) | (based << 4))).U16((ushort)((s.Character ? 1 : 2) | (next << 4))).U16(0).U16((ushort)(s.Listed ? 0 : 0x4))
            .U16((ushort)s.Name.Length).Add(Encoding.Unicode.GetBytes(s.Name)).U16(0);
        if (!s.Character)
        {
            byte[] paragraph = StyleParagraph(s);
            b.U16((ushort)(paragraph.Length + 2)).U16((ushort)index).Add(paragraph).Align(2);
        }

        byte[] characters = StyleCharacters(s);
        b.U16((ushort)characters.Length).Add(characters).Align(2);
        byte[] result = b.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(6), (ushort)result.Length);
        return result;
    }

    private static byte[] StyleParagraph(StyleDef s)
    {
        var b = new Bytes();
        if (s.Align is { } align)
        {
            Align(b, align);
        }

        if (s.Outline is int level)
        {
            b.Sprm(0x2405, (byte)1).Sprm(0x2640, (byte)level);
        }

        if (s.KeepNext)
        {
            b.Sprm(0x2406, (byte)1);
        }

        if (s.PageBreakBefore)
        {
            b.Sprm(0x2407, (byte)1);
        }

        if (s.RuleTop is { } top)
        {
            b.Sprm(0x6424, Border80(4, 4)).SprmBlock(0xC64E, Border(top, 4, 4));
        }

        if (s.RuleLeft is { } leftRule)
        {
            b.Sprm(0x6425, Border80(18, 8)).SprmBlock(0xC64F, Border(leftRule, 18, 8));
        }

        if (s.Fill is { } fill)
        {
            b.SprmBlock(0xC64D, Shade(fill));
        }

        if (s.Tab is int tab)
        {
            b.SprmBlock(0xC60D, Tabs([(tab, "left")]));
        }

        if (s.Right is int right)
        {
            b.Sprm(0x840E, (ushort)right).Sprm(0x845D, (ushort)right);
        }

        if (s.Left is int left)
        {
            b.Sprm(0x840F, (ushort)left).Sprm(0x845E, (ushort)left);
        }

        if (s.Hanging is int hanging)
        {
            b.Sprm(0x8411, unchecked((ushort)-hanging)).Sprm(0x8460, unchecked((ushort)-hanging));
        }

        if (s.Line is int line)
        {
            b.U16(0x6412).U16(unchecked((ushort)(s.LineExact ? -line : line))).U16((ushort)(s.LineExact ? 0 : 1));
        }

        if (s.Before is int before)
        {
            b.Sprm(0xA413, (ushort)before);
        }

        if (s.After is int after)
        {
            b.Sprm(0xA414, (ushort)after);
        }

        return (s.Id == "ListParagraph" ? b.Sprm(0x246D, (byte)1) : b).ToArray();
    }

    private byte[] StyleCharacters(StyleDef s)
    {
        var b = new Bytes();
        if (s.Mono || s.Id == "Normal")
        {
            ushort font = (ushort)(s.Mono ? 1 : 0);
            b.Sprm(0x4A4F, font).Sprm(0x4A50, font).Sprm(0x4A51, font);
        }

        if (s.Id == "Normal")
        {
            ushort language = (ushort)Word.LanguageId(o.Lang);
            b.Sprm(0x486D, language).Sprm(0x4873, language);
        }

        if (s.Bold)
        {
            b.Sprm(0x0835, (byte)1);
        }

        if (s.Italic)
        {
            b.Sprm(0x0836, (byte)1);
        }

        if (s.Super)
        {
            b.Sprm(0x2A48, (byte)1);
        }

        if (s.Size is int size)
        {
            b.Sprm(0x4A43, (ushort)size);
        }

        if (s.Color is { } color)
        {
            b.U16(0x6870).Add(Color(color));
        }

        return (s.Character && s.Fill is { } fill ? b.SprmBlock(0xCA71, Shade(fill)) : b).ToArray();
    }

    private byte[] Fonts()
    {
        var b = new Bytes().U16((ushort)fonts.Count).U16(0);
        for (int i = 0; i < fonts.Count; i++)
        {
            // Roman and variable, modern and fixed, or a symbol font
            var font = new Bytes().U8((byte)(i == 1 ? 0x35 : 0x16)).U16(400).U8((byte)(i == 2 ? 2 : 0)).U8(0).Add(new byte[10 + 24]).Add(Encoding.Unicode.GetBytes(fonts[i])).U16(0).ToArray();
            b.U8((byte)font.Length).Add(font);
        }

        return b.ToArray();
    }

    /// <summary>The lists, each with nine levels of bullets or numbers, and the entries paragraphs name them by.</summary>
    private void Lists(Bytes table, (int At, int Length)[] places)
    {
        table.Align(2);
        int start = table.Length;
        table.U16((ushort)lists.Count);
        foreach (int id in lists.Keys)
        {
            table.U32((uint)(1000 + id)).U32((uint)(2000 + id));
            for (int i = 0; i < 9; i++)
            {
                table.U16(NoStyle);
            }

            table.U8(0).U8(0);
        }

        places[73] = (start, table.Length - start);
        foreach (var (id, ordered) in lists)
        {
            for (int depth = 0; depth < 9; depth++)
            {
                int hanging = ordered ? 400 : 360, left = Word.ListIndent(new ListPlace(id, ordered, depth, 1));
                byte[] paragraph = new Bytes().SprmBlock(0xC60D, Tabs([(left, "left")])).Sprm(0x840F, (ushort)left).Sprm(0x8411, unchecked((ushort)-hanging))
                    .Sprm(0x845E, (ushort)left).Sprm(0x8460, unchecked((ushort)-hanging)).ToArray();
                string mark = ordered ? (char)depth + "." : Word.Bullet(depth).ToString();
                table.U32(1).U8((byte)(ordered ? 0 : 23)).U8(0).U8((byte)(ordered ? 1 : 0)).Add(new byte[8]).U8(0).U32(0).U32(0).U8(0).U8((byte)paragraph.Length).U8(0).U8(0)
                    .Add(paragraph).U16((ushort)mark.Length).Add(Encoding.Unicode.GetBytes(mark));
            }
        }

        table.Align(2);
        start = table.Length;
        table.U32((uint)lists.Count);
        foreach (int id in lists.Keys)
        {
            table.U32((uint)(1000 + id)).Add(new byte[12]);
        }

        lists.Keys.ToList().ForEach(_ => table.U32(0xFFFFFFFF));
        places[74] = (start, table.Length - start);
    }

    /// <summary>The title and authors, where file managers look for them.</summary>
    private byte[] Summary()
    {
        var values = new List<(uint Id, byte[] Value)> { (1, [2, 0, 0, 0, .. BitConverter.GetBytes((ushort)65001), 0, 0]) };
        foreach (var (id, value) in new[] { (2u, o.Title), (3u, o.Subject), (4u, o.Authors.Count > 0 ? string.Join("; ", o.Authors) : null), (18u, "Sinew documents plugin") })
        {
            if (value is not null)
            {
                byte[] encoded = [.. Encoding.UTF8.GetBytes(value), 0];
                values.Add((id, new Bytes().U32(30).U32((uint)encoded.Length).Add(encoded).Align(4).ToArray()));
            }
        }

        var set = new Bytes().U32((uint)(8 + values.Count * 8 + values.Sum(v => v.Value.Length))).U32((uint)values.Count);
        int at = 8 + values.Count * 8;
        foreach (var (id, value) in values)
        {
            set.U32(id).U32((uint)at);
            at += value.Length;
        }

        values.ForEach(v => set.Add(v.Value));
        return new Bytes().U16(0xFFFE).U16(0).U32(0x00020005).Add(new byte[16]).U32(1).Add(new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9").ToByteArray()).U32(48).Add(set.ToArray()).ToArray();
    }

    private static byte[] ObjectKind()
    {
        static byte[] Text(string text) => new Bytes().U32((uint)text.Length + 1).Add(Encoding.ASCII.GetBytes(text)).U8(0).ToArray();
        return new Bytes().U16(1).U16(0xFFFE).U32(0x0A03).U32(0xFFFFFFFF).Add(new Guid("00020906-0000-0000-C000-000000000046").ToByteArray())
            .Add(Text("Microsoft Word Document")).Add(Text("MSWordDoc")).Add(Text("Word.Document.8")).U32(0x71B239F4).Add(new byte[12]).ToArray();
    }
}

/// <summary>Bytes in the order Word reads them, low first.</summary>
public sealed class Bytes
{
    private byte[] buffer = new byte[256];

    public int Length { get; private set; }

    public Span<byte> Span => buffer.AsSpan(0, Length);

    public byte[] ToArray() => Span.ToArray();

    private Span<byte> Next(int count)
    {
        if (Length + count > buffer.Length)
        {
            Array.Resize(ref buffer, Math.Max(buffer.Length * 2, Length + count));
        }

        Length += count;
        return buffer.AsSpan(Length - count, count);
    }

    public Bytes U8(byte value) => Add([value]);

    public Bytes U16(ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(Next(2), value);
        return this;
    }

    public Bytes U32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(Next(4), value);
        return this;
    }

    public Bytes Add(ReadOnlySpan<byte> value)
    {
        value.CopyTo(Next(value.Length));
        return this;
    }

    /// <summary>Zeros up to a multiple of <paramref name="size"/>.</summary>
    public Bytes Align(int size)
    {
        while (Length % size != 0)
        {
            U8(0);
        }

        return this;
    }

    // a property ("sprm" in Word's own words): its number, then its value in the size the number says

    public Bytes Sprm(ushort code, byte value) => U16(code).U8(value);

    public Bytes Sprm(ushort code, ushort value) => U16(code).U16(value);

    public Bytes Sprm(ushort code, uint value) => U16(code).U32(value);

    public Bytes SprmBlock(int code, byte[] value) => U16((ushort)code).U8((byte)value.Length).Add(value);
}
