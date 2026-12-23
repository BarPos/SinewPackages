using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>The pictures Typst draws for formats that cannot show SVG or maths: formulas, and copies of SVG pictures.</summary>
public sealed class Pictures
{
    private readonly Dictionary<SinewPicture, (byte[] Png, byte[]? Svg)> copies = new(ReferenceEqualityComparer.Instance);
    private readonly MathPictures maths;

    private Pictures(MathPictures maths) => this.maths = maths;

    /// <summary>A formula as a PNG picture, or null when it was not drawn.</summary>
    public MathPictures.Drawn? Formula(string math, bool display) => maths.Of(math, display);

    /// <summary>An SVG picture as PNG, and as an SVG simple enough for word processors; null without Typst.</summary>
    public (byte[] Png, byte[]? Svg)? Of(SinewPicture picture) => copies.TryGetValue(picture, out var copy) ? copy : null;

    /// <summary>Draws the document's SVG pictures, and its formulas but for those the format writes itself.</summary>
    public static Pictures Of(Prepared doc, Func<string, bool, bool> isWritten, bool svg)
    {
        var o = doc.Options;
        var formulas = MathPictures.In(doc).Where(m => !isWritten(m.Math, m.Display)).ToList();
        var result = new Pictures(MathPictures.Draw(formulas, o, "png", o.Size));
        var pictures = InSvg(doc.Blocks);
        if (pictures.Count == 0)
        {
            return result;
        }

        var (pieces, files) = Pieces(pictures);
        var png = Typst.Pieces(pieces, "png", o, 10, files);

        for (int i = 0; i < pictures.Count && png is not null; i++)
        {
            result.copies[pictures[i]] = (png[i], svg ? Simple(pictures[i].Data) : null);
        }

        return result;
    }

    /// <summary>Every SVG picture in the blocks, once.</summary>
    public static List<SinewPicture> InSvg(IEnumerable<DocBlock> blocks)
        => [.. Tree.All(blocks).OfType<DocImage>().Select(i => i.Picture).Where(p => p.Mime == SinewPicture.Svg).Distinct(ReferenceEqualityComparer.Instance).Cast<SinewPicture>()];

    /// <summary>Typst markup that draws each picture at its size, and the files it reads.</summary>
    public static (List<string> Markup, List<(string Name, byte[] Data)> Files) Pieces(IReadOnlyList<SinewPicture> pictures) => (
        [.. pictures.Select((p, i) => string.Create(CultureInfo.InvariantCulture, $"#image(\"picture-{i}.svg\", width: {Math.Round(Math.Max(1, p.Width) * 0.75, 3)}pt)"))],
        [.. pictures.Select((p, i) => ($"picture-{i}.svg", p.Data))]);

    /// <summary>
    /// An SVG picture without what only a browser needs: the texts shown on hover, and the see-through marks that
    /// catch the pointer, which word processors draw black.
    /// </summary>
    public static byte[] Simple(byte[] svg)
    {
        try
        {
            var root = XElement.Parse(Encoding.UTF8.GetString(svg), LoadOptions.PreserveWhitespace);
            root.Descendants().Where(e => e.Name.LocalName is "title" or "script").Remove();
            root.Descendants().Where(e => (string?)e.Attribute("fill") == "transparent" && e.Attribute("stroke") is null && e.Name.LocalName != "g").Remove();
            foreach (var paint in root.Descendants().Attributes().Where(a => a.Name.LocalName is "fill" or "stroke" && a.Value == "transparent").ToList())
            {
                paint.Value = "none";
            }

            return Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting));
        }
        catch (XmlException)
        {
            return svg;
        }
    }
}
