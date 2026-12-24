using System.Text;
using System.Xml.Linq;

namespace SinewPlugins.Documents;

/// <summary>Reads the MathML Typst writes, for the formats with maths of their own (Word, OpenDocument, LaTeX).</summary>
public static class MathMl
{
    public const string Namespace = "http://www.w3.org/1998/Math/MathML";

    /// <summary>The styles Unicode has separate mathematical letters for.</summary>
    [Flags]
    public enum Letters
    {
        Plain = 0,
        Bold = 1,
        Italic = 2,
        Script = 4,
        Fraktur = 8,
        Double = 16,
        Sans = 32,
        Mono = 64,
    }

    // first code point, style; 52 letters each, A–Z then a–z
    private static readonly (int Start, Letters Style)[] Latin =
    [
        (0x1D400, Letters.Bold), (0x1D434, Letters.Italic), (0x1D468, Letters.Bold | Letters.Italic), (0x1D49C, Letters.Script),
        (0x1D4D0, Letters.Script | Letters.Bold), (0x1D504, Letters.Fraktur), (0x1D538, Letters.Double), (0x1D56C, Letters.Fraktur | Letters.Bold),
        (0x1D5A0, Letters.Sans), (0x1D5D4, Letters.Sans | Letters.Bold), (0x1D608, Letters.Sans | Letters.Italic),
        (0x1D63C, Letters.Sans | Letters.Bold | Letters.Italic), (0x1D670, Letters.Mono),
    ];

    // 58 letters each, in the order of GreekLetters
    private static readonly (int Start, Letters Style)[] Greek =
    [
        (0x1D6A8, Letters.Bold), (0x1D6E2, Letters.Italic), (0x1D71C, Letters.Bold | Letters.Italic), (0x1D756, Letters.Sans | Letters.Bold),
        (0x1D790, Letters.Sans | Letters.Bold | Letters.Italic),
    ];

    private const string GreekLetters = "ΑΒΓΔΕΖΗΘΙΚΛΜΝΞΟΠΡϴΣΤΥΦΧΨΩ∇αβγδεζηθικλμνξοπρςστυφχψω∂ϵϑϰϕϱϖ";

    private static readonly (int Start, Letters Style)[] Digits =
    [
        (0x1D7CE, Letters.Bold), (0x1D7D8, Letters.Double), (0x1D7E2, Letters.Sans), (0x1D7EC, Letters.Sans | Letters.Bold), (0x1D7F6, Letters.Mono),
    ];

    /// <summary>Mathematical letters Unicode had before it gave each style a block of its own.</summary>
    private static readonly Dictionary<int, (string Text, Letters Style)> Older = new()
    {
        [0x210E] = ("h", Letters.Italic), [0x1D6A4] = ("ı", Letters.Italic), [0x1D6A5] = ("ȷ", Letters.Italic),
        [0x212C] = ("B", Letters.Script), [0x2130] = ("E", Letters.Script), [0x2131] = ("F", Letters.Script), [0x210B] = ("H", Letters.Script),
        [0x2110] = ("I", Letters.Script), [0x2112] = ("L", Letters.Script), [0x2133] = ("M", Letters.Script), [0x211B] = ("R", Letters.Script),
        [0x212F] = ("e", Letters.Script), [0x210A] = ("g", Letters.Script), [0x2134] = ("o", Letters.Script),
        [0x212D] = ("C", Letters.Fraktur), [0x210C] = ("H", Letters.Fraktur), [0x2111] = ("I", Letters.Fraktur), [0x211C] = ("R", Letters.Fraktur),
        [0x2128] = ("Z", Letters.Fraktur),
        [0x2102] = ("C", Letters.Double), [0x210D] = ("H", Letters.Double), [0x2115] = ("N", Letters.Double), [0x2119] = ("P", Letters.Double),
        [0x211A] = ("Q", Letters.Double), [0x211D] = ("R", Letters.Double), [0x2124] = ("Z", Letters.Double),
    };

    /// <summary>A mathematical letter as the ordinary letter and its style: 𝑥 → x, italic.</summary>
    public static (string Text, Letters Style) Letter(Rune rune)
    {
        int c = rune.Value;
        if (Older.TryGetValue(c, out var older))
        {
            return older;
        }

        if (c is >= 0x1D400 and < 0x1D6A4)
        {
            var (start, style) = Latin.Last(l => l.Start <= c);
            int i = c - start;
            return (((char)(i < 26 ? 'A' + i : 'a' + i - 26)).ToString(), style);
        }

        if (c is >= 0x1D6A8 and < 0x1D7CA)
        {
            var (start, style) = Greek.Last(l => l.Start <= c);
            return (GreekLetters[c - start].ToString(), style);
        }

        if (c is >= 0x1D7CE and <= 0x1D7FF)
        {
            var (start, style) = Digits.Last(l => l.Start <= c);
            return (((char)('0' + c - start)).ToString(), style);
        }

        return (rune.ToString(), Letters.Plain);
    }

    /// <summary>A text's letters, those of one style together; variation selectors, which only pick a glyph, left out.</summary>
    public static List<(string Text, Letters Style)> Split(string text)
    {
        var result = new List<(string Text, Letters Style)>();
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is >= 0xFE00 and <= 0xFE0F)
            {
                continue;
            }

            var (letter, style) = Letter(rune);
            if (result.Count > 0 && result[^1].Style == style)
            {
                result[^1] = (result[^1].Text + letter, style);
            }
            else
            {
                result.Add((letter, style));
            }
        }

        return result;
    }

    /// <summary>The element in the MathML namespace, as XML formats need it.</summary>
    public static XElement Named(XElement math)
    {
        XNamespace ns = Namespace;
        XElement Copy(XElement e) => new(ns + e.Name.LocalName,
            e.Attributes().Where(a => a.Name.LocalName != "style"),
            e.Nodes().Select(n => n is XElement child ? Copy(child) : (object)new XText(((XText)n).Value)));
        return Copy(math);
    }

    /// <summary>Operators that take limits or a range and stand before what they apply to.</summary>
    public static bool IsLargeOperator(string text) => text.Length == 1 && "∑∏∐∫∬∭∮∯∰∱∲∳⋀⋁⋂⋃⨀⨁⨂⨃⨄⨅⨆".Contains(text[0]);

    /// <summary>Whether an operator ends the part a large operator before it applies to.</summary>
    public static bool EndsTerm(XElement e) => e.Name.LocalName == "mo" && e.Value.Trim() is "=" or "≠" or "<" or ">" or "≤" or "≥" or "≈" or "≡" or "∼" or "≔" or "∝"
        or "+" or "−" or "±" or "," or ";" or "→" or "⇒" or "⇔" or "↦" or "∈" or "⊂" or "⊆";

    /// <summary>The brackets around a row: the opening and closing operator, and what is between them; null for a row without.</summary>
    public static (string Open, string Close, List<XElement> Inside)? Fence(XElement row)
    {
        var children = row.Elements().ToList();
        if (row.Name.LocalName != "mrow" || children.Count < 2 || children[0].Name.LocalName != "mo")
        {
            return null;
        }

        string open = children[0].Value.Trim(), close = children[^1].Name.LocalName == "mo" ? children[^1].Value.Trim() : "";
        bool opens = open.Length == 1 && "([{|‖⌊⌈⟨⟦".Contains(open[0]);
        bool closes = close.Length == 1 && ")]}|‖⌋⌉⟩⟧".Contains(close[0]);
        return !opens ? null
            : closes ? (open, close, children[1..^1])
            : children.Count == 2 && children[1].Name.LocalName == "mtable" ? (open, "", children[1..])
            : null;
    }

    /// <summary>Whether an operator is a name, such as sin or lim.</summary>
    public static bool IsFunctionName(XElement e) => e.Name.LocalName == "mo" && e.Value.Length > 1 && e.Value.All(c => char.IsLetter(c) || c == ' ' || c == '\u2009');

    /// <summary>A length such as 0.1667em, in em.</summary>
    public static double Em(string? length) => length is not null && length.EndsWith("em", StringComparison.Ordinal)
        && double.TryParse(length[..^2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double em) ? em : 0;
}
