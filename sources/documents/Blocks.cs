using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

// Parts of a document that only this plugin knows. Sinew's document model has no block for them, so they travel
// between the plugin's functions and its writers as raw blocks whose format starts with "documents:", which other
// writers leave out, and become the blocks below when the document is prepared.

/// <summary>A list of the document's figures, tables or listings, as the contents list its sections.</summary>
public sealed record DocListOf(string Kind) : DocBlock
{
    public const string Figures = "figures";
    public const string Tables = "tables";
    public const string Listings = "listings";
}

/// <summary>Where the appendices start: the sections after it, at the same level, are lettered A, B, C…</summary>
public sealed record DocAppendix : DocBlock;

/// <summary>Where the reference list goes, instead of the end.</summary>
public sealed record DocReferences : DocBlock;

/// <summary>Short lines set side by side, as at the top of an invoice: each row has a left and a right part.</summary>
public sealed record DocSides(IReadOnlyList<(IReadOnlyList<DocSideLine> Left, IReadOnlyList<DocSideLine> Right)> Rows) : DocBlock;

/// <summary>A line of <see cref="DocSides"/>.</summary>
/// <param name="Text">The text.</param>
/// <param name="Kind">title, label (small and grey) or text.</param>
public sealed record DocSideLine(string Text, string Kind = "text");

/// <summary>Sources cited together, as <c>[@a; @b]</c>, or one after another.</summary>
public sealed record DocCites(IReadOnlyList<string> Keys) : DocInline;

/// <summary>How the plugin's own parts travel through Sinew.</summary>
public static class OwnParts
{
    private const string Prefix = "documents:";

    public static DocRaw ListOf(string kind) => new(Prefix + "list-of", kind);

    public static DocRaw Appendix() => new(Prefix + "appendix", "");

    public static DocRaw Bibliography(IEnumerable<string> files) => new(Prefix + "bibliography", string.Join('\n', files));

    /// <summary>Whether a raw block is one of the plugin's own parts.</summary>
    public static bool IsOwn(DocRaw raw) => raw.Format.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The block a raw block of the plugin's own stands for.</summary>
    public static DocBlock Read(DocRaw raw) => raw.Format[Prefix.Length..] switch
    {
        "list-of" => new DocListOf(raw.Text),
        "appendix" => new DocAppendix(),
        "bibliography" => new DocReferences(),
        var other => throw new SinewPluginException($"this version of the documents plugin has no part '{other}'"),
    };

    /// <summary>The bibliography files named inside the document by <c>documents.bibliography(…)</c>.</summary>
    public static IEnumerable<string> BibliographyFiles(IEnumerable<DocBlock> blocks) => Tree.All(blocks).OfType<DocRaw>()
        .Where(r => r.Format == Prefix + "bibliography").SelectMany(r => r.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>Walks a document.</summary>
public static class Tree
{
    /// <summary>Every block, each before the blocks inside it, in reading order. Footnotes are not entered.</summary>
    public static IEnumerable<DocBlock> All(IEnumerable<DocBlock> blocks)
    {
        foreach (var block in blocks)
        {
            yield return block;
            var inside = block switch
            {
                DocSection s => All(s.Blocks),
                DocList l => l.Items.SelectMany(All),
                DocQuote q => All(q.Blocks),
                DocFigure f => All([f.Body]),
                _ => [],
            };
            foreach (var inner in inside)
            {
                yield return inner;
            }
        }
    }

    /// <summary>Every inline, each before those inside it, in reading order; the contents of footnotes included.</summary>
    public static IEnumerable<DocInline> Inlines(IEnumerable<DocBlock> blocks)
    {
        foreach (var block in blocks)
        {
            var inside = block switch
            {
                DocParagraph p => Inlines(p.Inlines),
                DocSection s => Inlines(s.Blocks),
                DocList l => l.Items.SelectMany(Inlines),
                DocQuote q => Inlines(q.Blocks),
                DocFigure f => f.Body is DocTable ? Inlines(f.Caption ?? []).Concat(Inlines([f.Body])) : Inlines([f.Body]).Concat(Inlines(f.Caption ?? [])),
                _ => [],
            };
            foreach (var inline in inside)
            {
                yield return inline;
            }
        }
    }

    public static IEnumerable<DocInline> Inlines(IEnumerable<DocInline> inlines)
    {
        foreach (var inline in inlines)
        {
            yield return inline;
            var inside = inline switch
            {
                DocStrong s => Inlines(s.Inlines),
                DocEmphasis e => Inlines(e.Inlines),
                DocLink l => Inlines(l.Inlines),
                DocFootnote f => Inlines(f.Blocks),
                _ => [],
            };
            foreach (var inner in inside)
            {
                yield return inner;
            }
        }
    }
}
