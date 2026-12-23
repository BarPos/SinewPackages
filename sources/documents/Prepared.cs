using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// A document ready for a writer: Markdown read, options checked, citations checked against the bibliography,
/// and <c>@word</c> that names no label or entry left as the text it was (such as an <c>@handle</c>).
/// </summary>
public sealed class Prepared
{
    private Prepared(SinewDocument document, Options options, List<DocBlock> blocks, IReadOnlySet<string> keys, HashSet<string> labels, bool part = false)
    {
        this.part = part;
        Document = document;
        Options = options;
        Labels = labels;
        Words = Words.For(options.Lang);
        Keys = keys;
        Blocks = Grouped(MapInlines(blocks, Resolve));
        Abstract = options.Abstract is { } text ? Group(Map(Markup.Inlines(text, full: true), Resolve)) : [];
        Numbers = new Numbers(Blocks, options.Numbering, Words);
    }

    // a part shown on its own does not know the document's bibliography yet
    private readonly bool part;

    public SinewDocument Document { get; }

    public Options Options { get; }

    public List<DocBlock> Blocks { get; }

    /// <summary>The abstract's text, read like the rest of the document.</summary>
    public IReadOnlyList<DocInline> Abstract { get; }

    /// <summary>The keys of the bibliography's entries.</summary>
    public IReadOnlySet<string> Keys { get; }

    /// <summary>The numbers of sections, figures, tables and equations.</summary>
    public Numbers Numbers { get; }

    /// <summary>The words of the document's language.</summary>
    public Words Words { get; }

    /// <summary>Every label a section, figure, table or equation has.</summary>
    public HashSet<string> Labels { get; }

    public IReadOnlyList<string> Sources => Options.Sources ? Content.Sources(Document) : [];

    /// <summary>Whether the document cites anything, so it ends with a reference list.</summary>
    public bool Cites { get; private set; }

    public static Prepared From(object? value, IReadOnlyDictionary<string, object?> options, string path)
    {
        var document = Content.ToDocument(value);
        var o = Options.Read(options, document, path);
        if (o.Template == "invoice")
        {
            document = document with { Blocks = Invoice.Build(document, o) };
        }

        var blocks = Markup.Normalize(document.Blocks);
        // "# References" at the end is where the list goes, which brings its own heading
        if (o.Bibliography.Count > 0 && blocks is [.., DocSection { Label: null, Blocks.Count: 0, Title: var heading }] && (heading == Words.For(o.Lang).References || heading == "References"))
        {
            blocks = [.. blocks.SkipLast(1)];
        }

        var labels = new HashSet<string>(StringComparer.Ordinal);
        Collect(blocks, labels);
        return new Prepared(document, o, blocks, Bibliography.Keys(o.Bibliography), labels);
    }

    /// <summary>A part of a document shown on its own, with the usual options.</summary>
    public static Prepared Part(IReadOnlyList<DocBlock> blocks)
    {
        var document = new SinewDocument("", []);
        var options = Options.Read(new Dictionary<string, object?>(), document, "part.html");
        var read = Markup.Normalize(blocks);
        var labels = new HashSet<string>(StringComparer.Ordinal);
        Collect(read, labels);
        return new Prepared(document, options, read, new HashSet<string>(), labels, part: true);
    }

    /// <summary>The lines at the top of a memo: to, from, date and subject, those that are given.</summary>
    public IEnumerable<(string Label, string Value)> MemoRows() => new[]
    {
        (Words.To, string.Join(", ", Options.To)),
        (Words.From, string.Join(", ", Options.From.Count > 0 ? Options.From : Options.Authors)),
        (Words.Date, Options.Date ?? ""),
        (Words.Subject, Options.Subject ?? ""),
    }.Where(r => r.Item2.Length > 0);

    /// <summary>What stands in for a part written for another format.</summary>
    public static string OnlyIn(DocRaw raw) => $"[This part is only in the {raw.Format switch { "typst" => "PDF", "latex" => "LaTeX", var f => f.ToUpperInvariant() }} version.]";

    /// <summary>A caption as lists repeat it: without its footnotes.</summary>
    public static List<DocInline> WithoutNotes(IEnumerable<DocInline> inlines) => Map(inlines, i => [i], notes: false);

    private IEnumerable<DocInline> Resolve(DocInline inline)
    {
        switch (inline)
        {
            case DocRef r when Labels.Contains(r.Label):
                return [r];
            case DocRef r when Keys.Contains(r.Label):
                Cites = true;
                return [new DocCites([r.Label])];
            case DocRef r:
                return [new DocText("@" + r.Label)];
            case DocCite c when part:
                return [new DocText($"[@{c.Key}]")];
            case DocCite c when Options.Bibliography.Count == 0:
                throw new SinewPluginException($"[@{c.Key}] cites a source, so the document needs a bibliography: save … with {{ bibliography: \"references.bib\" }}");
            case DocCite c when !Keys.Contains(c.Key):
                throw new SinewPluginException($"the bibliography has no entry '{c.Key}'"
                    + (Documents.Options.Near(c.Key, Keys) is { } near ? $"; did you mean '{near}'?" : ""));
            case DocCite c:
                Cites = true;
                return [new DocCites([c.Key])];
            default:
                return [inline];
        }
    }

    private static void Collect(IEnumerable<DocBlock> blocks, HashSet<string> labels)
    {
        foreach (var block in blocks)
        {
            string? label = block switch
            {
                DocSection s => s.Label,
                DocFigure f => f.Label,
                DocTable t => t.Label,
                DocMath m => m.Label,
                _ => null,
            };
            if (label is not null && (label.Length == 0 || !label.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or ':' or '.') || !char.IsLetter(label[0])))
            {
                throw new SinewPluginException($"'{label}' cannot be a label: use letters, digits, '_', '-', ':' and '.', starting with a letter, such as \"fig:revenue\"");
            }

            if (label is not null && !labels.Add(label))
            {
                throw new SinewPluginException($"two parts of the document have the label '{label}'; each label names one section, figure, table or equation");
            }

            switch (block)
            {
                case DocSection s:
                    Collect(s.Blocks, labels);
                    break;
                case DocList l:
                    foreach (var item in l.Items)
                    {
                        Collect(item, labels);
                    }

                    break;
                case DocQuote q:
                    Collect(q.Blocks, labels);
                    break;
                case DocFigure { Body: DocTable { Label: { } inner } }:
                    labels.Add(inner);
                    break;
            }
        }
    }

    /// <summary>The blocks with every inline replaced by what <paramref name="map"/> makes of it, footnotes included.</summary>
    public static List<DocBlock> MapInlines(IEnumerable<DocBlock> blocks, Func<DocInline, IEnumerable<DocInline>> map)
    {
        List<DocInline> Inlines(IEnumerable<DocInline> inlines) => Map(inlines, map);

        DocBlock Block(DocBlock block) => block switch
        {
            DocParagraph p => new DocParagraph(Inlines(p.Inlines)),
            DocSection s => s with { Blocks = MapInlines(s.Blocks, map) },
            DocList l => l with { Items = [.. l.Items.Select(i => (IReadOnlyList<DocBlock>)MapInlines(i, map))] },
            DocQuote q => new DocQuote(MapInlines(q.Blocks, map)),
            DocFigure f => f with { Body = Block(f.Body), Caption = f.Caption is null ? null : Inlines(f.Caption) },
            _ => block,
        };

        return [.. blocks.Select(Block)];
    }

    private static List<DocInline> Map(IEnumerable<DocInline> inlines, Func<DocInline, IEnumerable<DocInline>> map, bool notes = true) => [.. inlines.SelectMany(i => i switch
    {
        DocStrong s => [new DocStrong(Map(s.Inlines, map, notes))],
        DocEmphasis e => [new DocEmphasis(Map(e.Inlines, map, notes))],
        DocLink l => [l with { Inlines = Map(l.Inlines, map, notes) }],
        DocFootnote when !notes => [],
        DocFootnote f => [new DocFootnote(MapInlines(f.Blocks, map))],
        _ => map(i),
    })];

    /// <summary>Sources cited one after another as one citation, as [@a; @b] means.</summary>
    private static List<DocInline> Group(IEnumerable<DocInline> inlines)
    {
        var result = new List<DocInline>();
        foreach (var inline in inlines)
        {
            if (inline is DocCites next && result.LastOrDefault() is DocCites before)
            {
                result[^1] = new DocCites([.. before.Keys, .. next.Keys]);
            }
            else
            {
                result.Add(inline switch
                {
                    DocStrong s => new DocStrong(Group(s.Inlines)),
                    DocEmphasis e => new DocEmphasis(Group(e.Inlines)),
                    DocLink l => l with { Inlines = Group(l.Inlines) },
                    DocFootnote f => new DocFootnote(Grouped(f.Blocks)),
                    _ => inline,
                });
            }
        }

        return result;
    }

    private static List<DocBlock> Grouped(IEnumerable<DocBlock> blocks) => [.. blocks.Select(b => b switch
    {
        DocParagraph p => new DocParagraph(Group(p.Inlines)),
        DocSection s => s with { Blocks = Grouped(s.Blocks) },
        DocList l => l with { Items = [.. l.Items.Select(i => (IReadOnlyList<DocBlock>)Grouped(i))] },
        DocQuote q => new DocQuote(Grouped(q.Blocks)),
        DocFigure f => f with { Body = Grouped([f.Body])[0], Caption = f.Caption is null ? null : Group(f.Caption) },
        _ => b,
    })];
}
