using System.Text;
using System.Xml.Linq;

namespace SinewPlugins.Documents;

/// <summary>Turns MathML into Word's own equations (Office Math), which can be edited in Word.</summary>
public static class Omml
{
    public const string Namespace = "http://schemas.openxmlformats.org/officeDocument/2006/math";

    /// <summary>The formula as an <c>m:oMath</c> element, or null when a part of it has no counterpart in Word.</summary>
    public static string? Write(XElement math)
    {
        try
        {
            return "<m:oMath>" + Row(math.Elements()) + "</m:oMath>";
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static string Row(IEnumerable<XElement> elements)
    {
        var sb = new StringBuilder();
        var list = elements.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            if (LargeOperator(list[i]) is { } large)
            {
                // Word puts what the operator applies to inside it: up to the next relation, sign or comma
                int end = i + 1;
                while (end < list.Count && !MathMl.EndsTerm(list[end]))
                {
                    end++;
                }

                if (end > i + 1)
                {
                    sb.Append("<m:nary><m:naryPr><m:chr m:val=\"").Append(large.Operator).Append("\"/><m:limLoc m:val=\"").Append(large.Beside ? "subSup" : "undOvr")
                        .Append("\"/>").Append(large.Under is null ? "<m:subHide m:val=\"1\"/>" : "").Append(large.Over is null ? "<m:supHide m:val=\"1\"/>" : "").Append("</m:naryPr><m:sub>")
                        .Append(Part(large.Under)).Append("</m:sub><m:sup>").Append(Part(large.Over)).Append("</m:sup><m:e>")
                        .Append(Row(list[(i + 1)..end])).Append("</m:e></m:nary>");
                    i = end - 1;
                    continue;
                }
            }

            sb.Append(One(list[i]));
        }

        return sb.ToString();
    }

    private static (string Operator, XElement? Under, XElement? Over, bool Beside)? LargeOperator(XElement e)
    {
        var parts = e.Elements().ToList();
        string kind = e.Name.LocalName;
        if (kind == "mo" && MathMl.IsLargeOperator(e.Value.Trim()))
        {
            return (e.Value.Trim(), null, null, false);
        }

        if (parts.Count < 2 || parts[0].Name.LocalName != "mo" || !MathMl.IsLargeOperator(parts[0].Value.Trim()))
        {
            return null;
        }

        string op = parts[0].Value.Trim();
        // inline sums are written with their limits beside them, as Typst sets them
        return kind switch
        {
            "msub" => (op, parts[1], null, true),
            "msup" => (op, null, parts[1], true),
            "msubsup" => (op, parts[1], parts[2], true),
            "munder" => (op, parts[1], null, false),
            "mover" => (op, null, parts[1], false),
            "munderover" => (op, parts[1], parts[2], false),
            _ => null,
        };
    }

    private static string Part(XElement? e) => e is null ? "" : e.Name.LocalName == "mrow" && MathMl.Fence(e) is null ? Row(e.Elements()) : Row([e]);

    private static string One(XElement e)
    {
        var parts = e.Elements().ToList();
        switch (e.Name.LocalName)
        {
            case "mo" when MathMl.IsFunctionName(e):
                return Run(e.Value) + (MathMl.Em((string?)e.Attribute("rspace")) > 0 ? Run("\u2009") : "");
            case "mi" or "mn" or "mo":
                return Run(e.Value);
            case "mtext":
                return $"<m:r><m:rPr><m:nor/></m:rPr>{Font}<m:t xml:space=\"preserve\">{DocxWriter.X(e.Value)}</m:t></m:r>";
            case "mspace":
                return MathMl.Em((string?)e.Attribute("width")) switch
                {
                    <= 0 => "",
                    < 0.2 => Run("\u2009"),
                    < 0.25 => Run("\u2005"),
                    < 0.5 => Run("\u2004"),
                    < 1.5 => Run("\u2003"),
                    _ => Run("\u2003\u2003"),
                };
            case "mrow" when MathMl.Fence(e) is { } fence:
                return $"<m:d><m:dPr><m:begChr m:val=\"{DocxWriter.X(fence.Open)}\"/><m:endChr m:val=\"{DocxWriter.X(fence.Close)}\"/></m:dPr><m:e>{Row(fence.Inside)}</m:e></m:d>";
            case "mrow" or "mstyle" or "mpadded" or "math":
                return Row(parts);
            case "msup":
                return $"<m:sSup><m:e>{Part(parts[0])}</m:e><m:sup>{Part(parts[1])}</m:sup></m:sSup>";
            case "msub":
                return $"<m:sSub><m:e>{Part(parts[0])}</m:e><m:sub>{Part(parts[1])}</m:sub></m:sSub>";
            case "msubsup":
                return $"<m:sSubSup><m:e>{Part(parts[0])}</m:e><m:sub>{Part(parts[1])}</m:sub><m:sup>{Part(parts[2])}</m:sup></m:sSubSup>";
            case "mfrac":
                string bar = (string?)e.Attribute("linethickness") is "0" or "0em" ? "<m:fPr><m:type m:val=\"noBar\"/></m:fPr>" : "";
                return $"<m:f>{bar}<m:num>{Part(parts[0])}</m:num><m:den>{Part(parts[1])}</m:den></m:f>";
            case "msqrt":
                return $"<m:rad><m:radPr><m:degHide m:val=\"1\"/></m:radPr><m:deg/><m:e>{Row(parts)}</m:e></m:rad>";
            case "mroot":
                return $"<m:rad><m:deg>{Part(parts[1])}</m:deg><m:e>{Part(parts[0])}</m:e></m:rad>";
            case "mover":
                return Over(parts[0], parts[1], (string?)e.Attribute("accent") == "true");
            case "munder":
                return Under(parts[0], parts[1]);
            case "munderover":
                return $"<m:limUpp><m:e>{Under(parts[0], parts[1])}</m:e><m:lim>{Part(parts[2])}</m:lim></m:limUpp>";
            case "mtable":
                return Table(e);
            default:
                throw new NotSupportedException(e.Name.LocalName);
        }
    }

    private static string Over(XElement body, XElement over, bool accent)
    {
        string mark = over.Value.Trim();
        return mark switch
        {
            "¯" or "‾" or "\u0304" or "\u0305" or "―" => $"<m:bar><m:barPr><m:pos m:val=\"top\"/></m:barPr><m:e>{Part(body)}</m:e></m:bar>",
            "⏞" or "⎴" or "⏜" => $"<m:groupChr><m:groupChrPr><m:chr m:val=\"{mark}\"/><m:pos m:val=\"top\"/><m:vertJc m:val=\"bot\"/></m:groupChrPr><m:e>{Part(body)}</m:e></m:groupChr>",
            _ when accent && mark.Length == 1 => $"<m:acc><m:accPr><m:chr m:val=\"{Combining(mark)}\"/></m:accPr><m:e>{Part(body)}</m:e></m:acc>",
            _ => $"<m:limUpp><m:e>{Part(body)}</m:e><m:lim>{Part(over)}</m:lim></m:limUpp>",
        };
    }

    private static string Under(XElement body, XElement under) => under.Value.Trim() switch
    {
        "_" or "\u0332" or "‾" or "―" => $"<m:bar><m:barPr><m:pos m:val=\"bot\"/></m:barPr><m:e>{Part(body)}</m:e></m:bar>",
        var mark and ("⏟" or "⎵" or "⏝") => $"<m:groupChr><m:groupChrPr><m:chr m:val=\"{mark}\"/></m:groupChrPr><m:e>{Part(body)}</m:e></m:groupChr>",
        _ => $"<m:limLow><m:e>{Part(body)}</m:e><m:lim>{Part(under)}</m:lim></m:limLow>",
    };

    /// <summary>Word's accents are combining characters.</summary>
    private static string Combining(string mark) => mark switch
    {
        "^" or "ˆ" => "\u0302",
        "~" or "˜" => "\u0303",
        "→" or "⃗" => "\u20D7",
        "." or "˙" => "\u0307",
        "¨" => "\u0308",
        "ˇ" => "\u030C",
        "´" => "\u0301",
        "`" => "\u0300",
        "˘" => "\u0306",
        _ => mark,
    };

    private static string Table(XElement table)
    {
        string kind = (string?)table.Attribute("class") ?? "";
        var rows = table.Elements("mtr").Select(r => r.Elements("mtd").ToList()).ToList();
        if (kind.Contains("multiline-equation", StringComparison.Ordinal) || kind.Contains("aligned", StringComparison.Ordinal))
        {
            // aligned lines: & marks where they line up
            string align = Run("&");
            return "<m:eqArr>" + string.Concat(rows.Select(r => "<m:e>" + string.Join(align, r.Select(c => Row(c.Elements()))) + "</m:e>")) + "</m:eqArr>";
        }

        int columns = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        string justify = kind.Contains("cases", StringComparison.Ordinal) || kind.Contains("left-align", StringComparison.Ordinal) ? "left"
            : kind.Contains("right-align", StringComparison.Ordinal) ? "right" : "center";
        return $"<m:m><m:mPr><m:mcs><m:mc><m:mcPr><m:count m:val=\"{columns}\"/><m:mcJc m:val=\"{justify}\"/></m:mcPr></m:mc></m:mcs></m:mPr>"
            + string.Concat(rows.Select(r => "<m:mr>" + string.Concat(Enumerable.Range(0, columns).Select(i => $"<m:e>{(i < r.Count ? Row(r[i].Elements()) : "")}</m:e>")) + "</m:mr>"))
            + "</m:m>";
    }

    private const string Font = "<w:rPr><w:rFonts w:ascii=\"Cambria Math\" w:hAnsi=\"Cambria Math\"/></w:rPr>";

    private static string Run(string text)
    {
        var sb = new StringBuilder();
        foreach (var (part, style) in MathMl.Split(text))
        {
            string script = (style & (MathMl.Letters.Script | MathMl.Letters.Fraktur | MathMl.Letters.Double | MathMl.Letters.Sans | MathMl.Letters.Mono)) switch
            {
                MathMl.Letters.Script => "<m:scr m:val=\"script\"/>",
                MathMl.Letters.Fraktur => "<m:scr m:val=\"fraktur\"/>",
                MathMl.Letters.Double => "<m:scr m:val=\"double-struck\"/>",
                MathMl.Letters.Sans => "<m:scr m:val=\"sans-serif\"/>",
                MathMl.Letters.Mono => "<m:scr m:val=\"monospace\"/>",
                _ => "",
            };
            string shape = (style.HasFlag(MathMl.Letters.Bold), style.HasFlag(MathMl.Letters.Italic)) switch
            {
                (true, true) => "bi",
                (true, false) => "b",
                (false, true) => "i",
                _ => "p",
            };
            sb.Append("<m:r><m:rPr>").Append(script).Append("<m:sty m:val=\"").Append(shape).Append("\"/></m:rPr>").Append(Font)
                .Append("<m:t xml:space=\"preserve\">").Append(DocxWriter.X(part)).Append("</m:t></m:r>");
        }

        return sb.ToString();
    }
}
