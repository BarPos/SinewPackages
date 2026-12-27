using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>A piece of formatted text Typst made: part of a citation, a reference or highlighted code.</summary>
/// <param name="Text">The text.</param>
/// <param name="Url">A web address the text links to.</param>
/// <param name="Key">The bibliography entry the text links to.</param>
/// <param name="Color">The text's colour, #rrggbb.</param>
public sealed record RichText(string Text, bool Bold = false, bool Italic = false, bool Super = false, string? Url = null, string? Key = null, string? Color = null);

/// <summary>An entry of the reference list: its label, such as "[1]" or none, and its text.</summary>
public sealed record Reference(string Key, string? Label, IReadOnlyList<RichText> Text);

/// <summary>
/// What Typst works out for the formats this plugin writes itself: formulas as MathML, code with colours, and
/// citations and the reference list in the document's style. Everything goes through Typst's HTML output in one
/// run, so every format shows the same as the PDF.
/// </summary>
public sealed partial class Typeset
{
    private readonly Dictionary<(string Math, bool Display), XElement> maths = [];
    private readonly Dictionary<DocCode, IReadOnlyList<IReadOnlyList<RichText>>> code = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<DocCites, (IReadOnlyList<RichText> Text, bool Note)> cites = new(ReferenceEqualityComparer.Instance);

    private Typeset()
    {
    }

    /// <summary>The entries the document cites, in the style's order.</summary>
    public IReadOnlyList<Reference> References { get; private set; } = [];

    /// <summary>A formula as a MathML <c>math</c> element, or null when Typst cannot write it as one.</summary>
    public XElement? Math(string math, bool display) => maths.GetValueOrDefault((math.Trim(), display));

    /// <summary>Code as lines of coloured text; without Typst, as it is.</summary>
    public IReadOnlyList<IReadOnlyList<RichText>> Code(DocCode block) => code.GetValueOrDefault(block)
        ?? [.. Lines(block.Code).Select(l => (IReadOnlyList<RichText>)[new RichText(l)])];

    /// <summary>A citation as it reads in the text. In styles that cite in notes, <c>Note</c> is true and the text belongs in a footnote.</summary>
    public (IReadOnlyList<RichText> Text, bool Note) Cite(DocCites cite) => cites.TryGetValue(cite, out var found)
        ? found
        : ([new RichText("[" + string.Join(", ", cite.Keys) + "]")], false);

    public static Typeset Of(Prepared doc)
    {
        var (blocks, options) = (doc.Blocks, doc.Options);
        var result = new Typeset();
        var inlines = Tree.Inlines(doc.Abstract).Concat(Tree.Inlines(blocks)).ToList();
        var formulas = options.MathPictures ? [] : inlines.OfType<DocInlineMath>().Select(m => (m.Math.Trim(), false))
            .Concat(Tree.All(blocks).OfType<DocMath>().Select(m => (m.Math.Trim(), true)))
            .Concat(FootnoteBlocks(inlines).OfType<DocMath>().Select(m => (m.Math.Trim(), true))).Distinct().ToList();
        var listings = Tree.All(blocks).Concat(FootnoteBlocks(inlines)).OfType<DocCode>().Where(c => c.Language is not ("text" or "")).ToList();
        var groups = doc.Cites ? inlines.OfType<DocCites>().ToList() : [];
        if (formulas.Count + listings.Count + groups.Count == 0)
        {
            return result;
        }

        if (Typst.Find(options) is null)
        {
            return groups.Count == 0 ? result : throw new SinewPluginException("citations " + Typst.Missing);
        }

        var source = new StringBuilder();
        var starts = new List<int>(); // the line each piece starts on, to know which piece a warning is about
        int line = 1;
        void Write(string value)
        {
            source.Append(value).Append('\n');
            line += value.Count(c => c == '\n') + 1;
        }

        void Piece(string markup)
        {
            starts.Add(line);
            Write($"#html.elem(\"div\", attrs: (id: \"piece-{starts.Count - 1}\"))[");
            Write(markup);
            Write("]");
        }

        Write($"#set text(lang: {TypstWriter.Str(options.Lang)})");

        // MathML has no line over an expression of its own, but an accent can be one
        Write("#show math.overline: it => math.accent(it.body, math.macron)");
        Write($"#set raw(syntaxes: {TypstWriter.Str(SinewSyntax.FileName)})");
        foreach (var (math, display) in formulas)
        {
            Piece(display ? $"$ {math} $" : $"${math}$");
        }

        foreach (var c in listings)
        {
            Piece($"#raw(block: true, lang: {TypstWriter.Str(c.Language)}, {TypstWriter.Str(c.Code)})");
        }

        // each group in the order of the text, which numbers them; then each key alone, to learn which entry it is
        var keys = groups.SelectMany(g => g.Keys).Distinct().ToList();
        foreach (var keysTogether in groups.Select(g => g.Keys).Concat(keys.Select(k => (IReadOnlyList<string>)[k])))
        {
            Piece(string.Concat(keysTogether.Select(k => $"#cite(label({TypstWriter.Str(k)}))")));
        }

        if (groups.Count > 0)
        {
            Piece(TypstWriter.BibliographyCall(options, title: "none"));
        }

        var (html, warnings) = Typst.Html(source.ToString(), options);
        var ignored = warnings.Where(w => w.Message.Contains("ignored during", StringComparison.Ordinal))
            .Select(w => starts.FindLastIndex(s => s <= w.Line)).ToHashSet();
        var body = Parse(html);
        var pieces = body.Descendants("div").Where(d => ((string?)d.Attribute("id"))?.StartsWith("piece-", StringComparison.Ordinal) == true)
            .ToDictionary(d => (string)d.Attribute("id")!, StringComparer.Ordinal);
        XElement At(int index) => pieces[$"piece-{index}"];

        int next = 0;
        foreach (var formula in formulas)
        {
            if (!ignored.Contains(next) && At(next).Descendants("math").FirstOrDefault() is { } math)
            {
                result.maths[formula] = math;
            }

            next++;
        }

        foreach (var c in listings)
        {
            result.code[c] = SplitLines(Rich(At(next++), []));
        }

        if (groups.Count == 0)
        {
            return result;
        }

        var ids = new Dictionary<string, string>(StringComparer.Ordinal); // Typst's name for an entry → its key
        var notes = body.Descendants("section").Where(s => (string?)s.Attribute("role") == "doc-endnotes").Descendants("li")
            .ToDictionary(li => (string?)li.Attribute("id") ?? "", StringComparer.Ordinal);
        for (int i = 0; i < keys.Count; i++)
        {
            var links = Links(At(next + groups.Count + i), notes);
            if (links.FirstOrDefault() is { } id)
            {
                ids.TryAdd(id, keys[i]);
            }
        }

        foreach (var group in groups)
        {
            var piece = At(next++);
            result.cites[group] = Note(piece, notes) is { } note ? (Rich(note, ids), true) : (Trimmed(Rich(piece, ids)), false);
        }

        next += keys.Count;
        result.References = [.. At(next).Descendants("li").Select(li =>
        {
            string id = (string?)li.Attribute("id") ?? "";
            var prefix = li.Elements("span").FirstOrDefault(s => (string?)s.Attribute("class") == "prefix");
            string? label = prefix?.Value.Trim();
            prefix?.Remove();
            return new Reference(ids.GetValueOrDefault(id, id), label, Trimmed(Rich(li, ids)));
        })];
        return result;
    }

    private static IEnumerable<DocBlock> FootnoteBlocks(IEnumerable<DocInline> inlines) => inlines.OfType<DocFootnote>().SelectMany(f => Tree.All(f.Blocks));

    /// <summary>The note a citation in a note style points to, or null when the citation stands in the text.</summary>
    private static XElement? Note(XElement piece, Dictionary<string, XElement> notes)
        => piece.Descendants("sup").FirstOrDefault(s => (string?)s.Attribute("role") == "doc-noteref")?.Element("a") is { } link
            && notes.TryGetValue(((string?)link.Attribute("href") ?? "").TrimStart('#'), out var note) ? note : null;

    private static IEnumerable<string> Links(XElement piece, Dictionary<string, XElement> notes)
        => (Note(piece, notes) ?? piece).Descendants("a").Where(a => a.Parent?.Attribute("role") is null || (string?)a.Parent.Attribute("role") != "doc-backlink")
            .Select(a => (string?)a.Attribute("href") ?? "").Where(h => h.StartsWith('#')).Select(h => h[1..]);

    [GeneratedRegex("<(br|img|hr|wbr|meta|link|input)\\b([^>]*?)/?>")]
    private static partial Regex VoidTags();

    /// <summary>Typst's HTML as XML, which it is but for its empty elements.</summary>
    private static XElement Parse(string html)
    {
        int start = html.IndexOf("<body>", StringComparison.Ordinal), end = html.LastIndexOf("</body>", StringComparison.Ordinal);
        string body = VoidTags().Replace(html[start..(end + "</body>".Length)], "<$1$2/>").Replace("&nbsp;", "\u00A0", StringComparison.Ordinal);
        try
        {
            return XElement.Parse(body, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            throw new SinewPluginException("could not read what Typst made: " + ex.Message);
        }
    }

    private static List<RichText> Rich(XElement element, Dictionary<string, string> ids)
    {
        var result = new List<RichText>();
        void Walk(XElement e, RichText style)
        {
            foreach (var node in e.Nodes())
            {
                if (node is XText text)
                {
                    result.Add(style with { Text = text.Value });
                }
                else if (node is XElement child && (string?)child.Attribute("role") != "doc-backlink")
                {
                    string css = (string?)child.Attribute("style") ?? "";
                    string href = child.Name.LocalName == "a" ? (string?)child.Attribute("href") ?? "" : "";
                    Walk(child, style with
                    {
                        Bold = style.Bold || child.Name.LocalName is "strong" or "b" || css.Contains("font-weight: bold", StringComparison.Ordinal),
                        Italic = style.Italic || child.Name.LocalName is "em" or "i" || css.Contains("font-style: italic", StringComparison.Ordinal),
                        Super = style.Super || child.Name.LocalName == "sup",
                        Url = href.StartsWith("http", StringComparison.Ordinal) ? href : style.Url,
                        Key = href.StartsWith('#') ? ids.GetValueOrDefault(href[1..]) : style.Key,
                        Color = ColorOf(css) ?? style.Color,
                    });
                }
            }
        }

        Walk(element, new RichText(""));
        return result;
    }

    private static string? ColorOf(string css)
    {
        int at = css.IndexOf("color: #", StringComparison.Ordinal);
        return at >= 0 && at + 14 <= css.Length ? css.Substring(at + 7, 7) : null;
    }

    /// <summary>Without the line breaks around a piece's markup.</summary>
    private static List<RichText> Trimmed(List<RichText> runs)
    {
        while (runs.Count > 0 && runs[0].Text.TrimStart().Length == 0)
        {
            runs.RemoveAt(0);
        }

        while (runs.Count > 0 && runs[^1].Text.TrimEnd().Length == 0)
        {
            runs.RemoveAt(runs.Count - 1);
        }

        if (runs.Count > 0)
        {
            runs[0] = runs[0] with { Text = runs[0].Text.TrimStart() };
            runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd() };
        }

        return runs;
    }

    private static List<IReadOnlyList<RichText>> SplitLines(List<RichText> runs)
    {
        var lines = new List<IReadOnlyList<RichText>>();
        var line = new List<RichText>();
        foreach (var run in runs)
        {
            string[] parts = run.Text.Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                {
                    lines.Add(line);
                    line = [];
                }

                if (parts[i].Length > 0)
                {
                    line.Add(run with { Text = parts[i] });
                }
            }
        }

        lines.Add(line);

        // the markup around the piece adds an empty line at each end
        while (lines.Count > 1 && lines[0].All(r => string.IsNullOrWhiteSpace(r.Text)))
        {
            lines.RemoveAt(0);
        }

        while (lines.Count > 1 && lines[^1].All(r => string.IsNullOrWhiteSpace(r.Text)))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }

    private static string[] Lines(string text) => text.Replace("\r", "", StringComparison.Ordinal).Split('\n');
}
