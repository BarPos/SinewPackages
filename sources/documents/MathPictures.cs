using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Maths for the formats that have none of their own (.rtf and .doc), and formulas the others cannot write: drawn
/// by Typst in one run, as SVG or PNG. Without Typst the writers show the formula's source instead.
/// </summary>
public sealed class MathPictures
{
    private readonly Dictionary<(string Math, bool Display), Drawn> pictures = [];

    private MathPictures()
    {
    }

    /// <summary>A formula drawn: the picture, its size in points, and how far it reaches below the baseline.</summary>
    public sealed record Drawn(byte[] Data, double Width, double Height, double Descent);

    public Drawn? Of(string math, bool display) => pictures.TryGetValue((math.Trim(), display), out var drawn) ? drawn : null;

    /// <summary>Every formula of the document, once, and whether it is displayed.</summary>
    public static List<(string Math, bool Display)> In(Prepared doc) => [.. In(doc.Blocks).Concat(In([new DocParagraph(doc.Abstract)])).Distinct()];

    /// <summary>Every formula in the blocks, footnotes included.</summary>
    public static IEnumerable<(string Math, bool Display)> In(IReadOnlyList<DocBlock> blocks)
    {
        var inlines = Tree.Inlines(blocks).ToList();
        return Tree.All(blocks).Concat(inlines.OfType<DocFootnote>().SelectMany(f => Tree.All(f.Blocks))).OfType<DocMath>().Select(m => (m.Math.Trim(), true))
            .Concat(inlines.OfType<DocInlineMath>().Select(m => (m.Math.Trim(), false)));
    }

    /// <summary>Draws the formulas as <paramref name="format"/> (svg or png) at <paramref name="size"/> points.</summary>
    public static MathPictures Draw(IReadOnlyList<(string Math, bool Display)> formulas, Options options, string format, double size)
    {
        var result = new MathPictures();

        // each inline formula is drawn twice: whole, and down to its baseline only, which gives its descent
        var pieces = new List<string>();
        foreach (var (math, display) in formulas)
        {
            pieces.Add(display ? "$ " + math + " $" : "$" + math + "$");
            if (!display)
            {
                pieces.Add("#text(bottom-edge: \"baseline\")[$" + math + "$]");
            }
        }

        var drawn = Typst.Pieces(pieces, format, options, size);
        if (drawn is null)
        {
            return result;
        }

        int at = 0;
        foreach (var key in formulas)
        {
            byte[] data = drawn[at++];
            var (w, h) = Size(data, format);
            double descent = 0;
            if (!key.Display)
            {
                var (_, above) = Size(drawn[at++], format);
                descent = Math.Max(0, h - above);
            }

            result.pictures[key] = new Drawn(data, w, h, descent);
        }

        return result;
    }

    private static (double, double) Size(byte[] data, string format)
    {
        if (format == "svg")
        {
            return SvgSize(data);
        }

        var (w, h) = PngSize(data);
        return (w * 72.0 / Typst.Ppi, h * 72.0 / Typst.Ppi);
    }

    /// <summary>The size of an SVG Typst drew, in points, from its width and height attributes.</summary>
    public static (double Width, double Height) SvgSize(byte[] svg)
    {
        string text = System.Text.Encoding.UTF8.GetString(svg, 0, Math.Min(svg.Length, 600));
        return (Attribute(text, "width"), Attribute(text, "height"));
    }

    private static double Attribute(string text, string name)
    {
        int at = text.IndexOf($" {name}=\"", StringComparison.Ordinal);
        if (at < 0)
        {
            return 0;
        }

        at += name.Length + 3;
        int end = text.IndexOf('"', at);
        string value = text[at..end];
        double scale = value.EndsWith("pt", StringComparison.Ordinal) ? 1 : value.EndsWith("px", StringComparison.Ordinal) ? 0.75 : 1;
        value = value.TrimEnd('p', 't', 'x');
        return double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v * scale : 0;
    }

    /// <summary>The size of a PNG in pixels, from its header.</summary>
    public static (int Width, int Height) PngSize(byte[] png)
        => png.Length < 24 ? (0, 0) : ((png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19], (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23]);
}
