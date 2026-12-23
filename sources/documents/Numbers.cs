using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// The numbers of sections, figures, tables, listings and equations, and what cross-references to them read, for
/// the writers that number things themselves; Typst and LaTeX number on their own.
/// </summary>
public sealed class Numbers
{
    private readonly Dictionary<DocBlock, string> numbered = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<DocBlock, string> anchors = new(ReferenceEqualityComparer.Instance);
    private readonly Words words;

    /// <summary>Label → how a reference to it reads, such as "Figure 2", and the anchor it links to.</summary>
    public Dictionary<string, (string Text, string Anchor)> Labels { get; } = new(StringComparer.Ordinal);

    public Numbers(IEnumerable<DocBlock> blocks, bool numberSections, Words words)
    {
        this.words = words;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        int equations = 0;
        var section = new List<int>();
        int appendixDepth = -1;
        int all = 0;

        string Next(string kind)
        {
            counts[kind] = counts.GetValueOrDefault(kind) + 1;
            return counts[kind].ToString(CultureInfo.InvariantCulture);
        }

        void Walk(IEnumerable<DocBlock> items, int depth)
        {
            foreach (var block in items)
            {
                switch (block)
                {
                    case DocAppendix when appendixDepth < 0:
                        appendixDepth = depth;
                        if (section.Count > depth)
                        {
                            section.RemoveRange(depth, section.Count - depth);
                        }

                        break;
                    case DocSection s:
                        if (section.Count == depth)
                        {
                            section.Add(0);
                        }

                        section[depth]++;
                        string number = string.Join('.', section.Take(depth + 1).Select((n, i) => i == appendixDepth ? Letter(n) : n.ToString(CultureInfo.InvariantCulture)));
                        numbered[s] = number;
                        anchors[s] = s.Label is { } name ? Anchor(name) : "sec-" + number.Replace('.', '-');
                        if (s.Label is { } sl)
                        {
                            string word = depth == appendixDepth ? words.Appendix : words.Section;
                            Labels[sl] = (numberSections ? word + " " + number : "“" + s.Title + "”", Anchor(sl));
                        }

                        Walk(s.Blocks, depth + 1);
                        section.RemoveRange(depth + 1, section.Count - depth - 1);
                        break;
                    case DocFigure f:
                        string kind = KindOf(f);
                        string? label = f.Label ?? (f.Body as DocTable)?.Label;
                        Number(f, Next(kind), WordFor(kind), label);
                        break;
                    case DocTable t when t.Title is not null || t.Label is not null:
                        Number(t, Next(DocListOf.Tables), words.Table, t.Label);
                        break;
                    case DocMath { Label: { } ml } m:
                        Number(m, (++equations).ToString(CultureInfo.InvariantCulture), words.Equation, ml);
                        break;
                    case DocList l:
                        foreach (var item in l.Items)
                        {
                            Walk(item, depth);
                        }

                        break;
                    case DocQuote q:
                        Walk(q.Blocks, depth);
                        break;
                }
            }
        }

        void Number(DocBlock block, string number, string word, string? label)
        {
            numbered[block] = number;
            anchors[block] = label is not null ? Anchor(label) : "item-" + (++all).ToString(CultureInfo.InvariantCulture);
            if (label is not null)
            {
                Labels[label] = (word + " " + number, Anchor(label));
            }
        }

        Walk(blocks, 0);
    }

    /// <summary>The number of a section, figure, table or equation, or null.</summary>
    public string? Of(DocBlock block) => numbered.TryGetValue(block, out string? n) ? n : null;

    /// <summary>The name links to a numbered block use.</summary>
    public string? AnchorOf(DocBlock block) => anchors.TryGetValue(block, out string? a) ? a : null;

    /// <summary>What a figure is counted with: figures, tables or listings.</summary>
    public static string KindOf(DocFigure figure) => figure.Body switch
    {
        DocTable => DocListOf.Tables,
        DocCode => DocListOf.Listings,
        _ => DocListOf.Figures,
    };

    /// <summary>The word before a figure's number.</summary>
    public string WordFor(string kind) => kind switch
    {
        DocListOf.Tables => words.Table,
        DocListOf.Listings => words.Listing,
        _ => words.Figure,
    };

    /// <summary>The numbered figures, tables or listings of a document, with their captions, for a list of them.</summary>
    public IEnumerable<(DocBlock Block, string Number, IReadOnlyList<DocInline> Caption)> Listed(IEnumerable<DocBlock> blocks, string kind)
    {
        foreach (var block in Tree.All(blocks))
        {
            IReadOnlyList<DocInline>? caption = block switch
            {
                DocFigure f when KindOf(f) == kind => f.Caption ?? (f.Body is DocTable { Title: { } inner } ? [new DocText(inner)] : []),
                DocTable t when kind == DocListOf.Tables => t.Title is null ? [] : [new DocText(t.Title)],
                _ => null,
            };
            if (caption is not null && Of(block) is { } number)
            {
                yield return (block, number, caption);
            }
        }
    }

    public static string Anchor(string label) => "ref-" + new string([.. label.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-')]);

    /// <summary>1 → A, 26 → Z, 27 → AA.</summary>
    private static string Letter(int n)
    {
        string text = "";
        while (n > 0)
        {
            n--;
            text = (char)('A' + n % 26) + text;
            n /= 26;
        }

        return text;
    }
}
