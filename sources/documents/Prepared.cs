using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// A document ready for a writer: Markdown read, options checked, citations checked against the bibliography,
/// and <c>@word</c> that names no label or entry left as the text it was (such as an <c>@handle</c>).
/// </summary>
public sealed class Prepared
{
    private Prepared(SinewDocument document, Options options, List<DocBlock> blocks, Bibliography? bibliography, HashSet<string> labels)
    {
        Document = document;
        Options = options;
        Blocks = blocks;
        Bibliography = bibliography;
        Labels = labels;
    }

    public SinewDocument Document { get; }

    public Options Options { get; }

    public List<DocBlock> Blocks { get; }

    public Bibliography? Bibliography { get; }

    /// <summary>Every label a section, figure, table or equation has.</summary>
    public HashSet<string> Labels { get; }

    public IReadOnlyList<string> Sources => Options.Sources ? Content.Sources(Document) : [];

    /// <summary>Whether the document cites anything, so it ends with a reference list.</summary>
    public bool Cites { get; private set; }

    public static Prepared From(object? value, IReadOnlyDictionary<string, object?> options, string path)
    {
        var document = Content.ToDocument(value);
        var o = Options.Read(options, document, path);
        var blocks = Markup.Normalize(document.Blocks);
        var labels = new HashSet<string>(StringComparer.Ordinal);
        Collect(blocks, labels);
        var bibliography = o.Bibliography is { } file ? new Bibliography(File.ReadAllText(file), o.Style) : null;
        var prepared = new Prepared(document, o, blocks, bibliography, labels);
        var resolved = MapInlines(blocks, prepared.Resolve);
        prepared.Blocks.Clear();
        prepared.Blocks.AddRange(resolved);
        return prepared;
    }

    private IEnumerable<DocInline> Resolve(DocInline inline)
    {
        switch (inline)
        {
            case DocRef r when Labels.Contains(r.Label):
                return [r];
            case DocRef r when Bibliography?.Has(r.Label) == true:
                Cites = true;
                return [new DocCite(r.Label)];
            case DocRef r:
                return [new DocText("@" + r.Label)];
            case DocCite c when Bibliography is null:
                throw new SinewPluginException($"[@{c.Key}] cites a source, so the document needs a bibliography: save … with {{ bibliography: \"references.bib\" }}");
            case DocCite c when !Bibliography.Has(c.Key):
                throw new SinewPluginException($"the bibliography has no entry '{c.Key}'"
                    + (Options.Near(c.Key, Bibliography.Keys) is { } near ? $"; did you mean '{near}'?" : ""));
            case DocCite c:
                Cites = true;
                return [c];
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
        List<DocInline> Inlines(IEnumerable<DocInline> inlines) => [.. inlines.SelectMany(i => i switch
        {
            DocStrong s => [new DocStrong(Inlines(s.Inlines))],
            DocEmphasis e => [new DocEmphasis(Inlines(e.Inlines))],
            DocLink l => [l with { Inlines = Inlines(l.Inlines) }],
            DocFootnote f => [new DocFootnote(MapInlines(f.Blocks, map))],
            _ => map(i),
        })];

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
}
