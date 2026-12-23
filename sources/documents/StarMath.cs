using System.Text;
using System.Xml.Linq;

namespace SinewPlugins.Documents;

/// <summary>
/// Turns MathML into the language of LibreOffice's formula editor, which it prefers to MathML when a formula has
/// both, and in which it loses nothing.
/// </summary>
public static class StarMath
{
    // operators with something on both sides
    private static readonly Dictionary<string, string> Between = new(StringComparer.Ordinal)
    {
        ["="] = "=", ["≠"] = "<>", ["<"] = "<", [">"] = ">", ["≤"] = "<=", ["≥"] = ">=", ["≈"] = "approx", ["≡"] = "equiv", ["∼"] = "sim", ["≃"] = "simeq", ["∝"] = "prop",
        ["≪"] = "<<", ["≫"] = ">>", ["×"] = "times", ["⋅"] = "cdot", ["·"] = "cdot", ["÷"] = "div", ["∗"] = "*", ["∘"] = "circ", ["⊕"] = "oplus", ["⊗"] = "otimes", ["⊙"] = "odot",
        ["∧"] = "and", ["∨"] = "or", ["∪"] = "union", ["∩"] = "intersection", ["∖"] = "setminus", ["∈"] = "in", ["∉"] = "notin", ["∋"] = "owns",
        ["⊂"] = "subset", ["⊆"] = "subseteq", ["⊃"] = "supset", ["⊇"] = "supseteq", ["→"] = "toward", ["⇒"] = "drarrow", ["⇐"] = "dlarrow", ["⇔"] = "dlrarrow",
        ["∥"] = "parallel", ["⊥"] = "ortho", ["⟂"] = "ortho", ["∣"] = "divides", ["/"] = "slash",
    };

    private static readonly Dictionary<string, string> Large = new(StringComparer.Ordinal)
    {
        ["∑"] = "sum", ["∏"] = "prod", ["∐"] = "coprod", ["∫"] = "int", ["∬"] = "iint", ["∭"] = "iiint", ["∮"] = "lint", ["∯"] = "llint", ["∰"] = "lllint", ["lim"] = "lim",
    };

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["∞"] = "infinity", ["\\"] = "backslash", ["∂"] = "partial", ["∇"] = "nabla", ["∀"] = "forall", ["∃"] = "exists", ["ℏ"] = "hbar", ["…"] = "dotslow", ["⋯"] = "dotsaxis", ["⋮"] = "dotsvert", ["⋱"] = "dotsdown", ["∅"] = "emptyset",
        ["ℕ"] = "setN", ["ℤ"] = "setZ", ["ℚ"] = "setQ", ["ℝ"] = "setR", ["ℂ"] = "setC",
        ["α"] = "%alpha", ["β"] = "%beta", ["γ"] = "%gamma", ["δ"] = "%delta", ["ε"] = "%varepsilon", ["ϵ"] = "%epsilon", ["ζ"] = "%zeta", ["η"] = "%eta", ["θ"] = "%theta", ["ι"] = "%iota", ["κ"] = "%kappa",
        ["λ"] = "%lambda", ["μ"] = "%mu", ["ν"] = "%nu", ["ξ"] = "%xi", ["π"] = "%pi", ["ρ"] = "%rho", ["σ"] = "%sigma", ["τ"] = "%tau", ["υ"] = "%upsilon", ["φ"] = "%varphi", ["ϕ"] = "%phi", ["χ"] = "%chi", ["ψ"] = "%psi", ["ω"] = "%omega",
        ["Γ"] = "%GAMMA", ["Δ"] = "%DELTA", ["Θ"] = "%THETA", ["Λ"] = "%LAMBDA", ["Ξ"] = "%XI", ["Π"] = "%PI", ["Σ"] = "%SIGMA", ["Υ"] = "%UPSILON", ["Φ"] = "%PHI", ["Ψ"] = "%PSI", ["Ω"] = "%OMEGA",
    };

    private static readonly Dictionary<string, string> Accents = new(StringComparer.Ordinal)
    {
        ["\u0302"] = "widehat", ["^"] = "widehat", ["\u0303"] = "widetilde", ["~"] = "widetilde", ["\u0304"] = "overline", ["¯"] = "overline", ["‾"] = "overline", ["\u0305"] = "overline", ["\u20D7"] = "widevec", ["→"] = "widevec",
        ["\u0307"] = "dot", ["\u0308"] = "ddot", ["\u030C"] = "check", ["\u0301"] = "acute", ["\u0300"] = "grave", ["\u0306"] = "breve",
    };

    private static readonly Dictionary<string, string> Brackets = new(StringComparer.Ordinal)
    {
        ["("] = "(", [")"] = ")", ["["] = "[", ["]"] = "]", ["{"] = "lbrace", ["}"] = "rbrace", ["⟨"] = "langle", ["⟩"] = "rangle", ["⌊"] = "lfloor", ["⌋"] = "rfloor",
        ["⌈"] = "lceil", ["⌉"] = "rceil", ["⟦"] = "ldbracket", ["⟧"] = "rdbracket", [""] = "none",
    };

    /// <summary>The formula, or null when a part of it has no counterpart.</summary>
    public static string? Write(XElement math)
    {
        try
        {
            return Row([.. math.Elements()]);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static string Row(List<XElement> elements)
    {
        var parts = new List<string>();
        bool operand = false; // whether what stands before can be an operator's left side
        for (int i = 0; i < elements.Count; i++)
        {
            var e = elements[i];
            string text = e.Value.Trim();
            bool last = i == elements.Count - 1;
            if (e.Name.LocalName == "mo" && Between.TryGetValue(text, out string? sign))
            {
                parts.Add((operand ? "" : "{} ") + sign + (last ? " {}" : ""));
                operand = false;
            }
            else if (e.Name.LocalName == "mo" && text is "+" or "−" or "-" or "±" or "∓")
            {
                parts.Add(text switch { "+" => "+", "±" => "+-", "∓" => "-+", _ => "-" } + (last ? " {}" : ""));
                operand = false;
            }
            else if (LargeOperator(e) is { } large)
            {
                parts.Add(large + (last ? " {}" : ""));
                operand = false;
            }
            else
            {
                parts.Add(One(e));
                operand = operand || e.Name.LocalName != "mspace";
            }
        }

        return string.Join(' ', parts.Where(p => p.Length > 0));
    }

    /// <summary>A sum, an integral or a limit, with what stands under and over it.</summary>
    private static string? LargeOperator(XElement e)
    {
        string tag = e.Name.LocalName;
        var parts = e.Elements().ToList();
        string text = (tag == "mo" ? e : parts.Count > 0 && parts[0].Name.LocalName == "mo" ? parts[0] : null)?.Value.Trim() ?? "";
        if (!Large.TryGetValue(text, out string? name))
        {
            return null;
        }

        return tag switch
        {
            "mo" => name,
            "munder" or "msub" => $"{name} from {Group(parts[1])}",
            "mover" or "msup" => $"{name} to {Group(parts[1])}",
            "munderover" or "msubsup" => $"{name} from {Group(parts[1])} to {Group(parts[2])}",
            _ => null,
        };
    }

    private static string Group(XElement e) => "{" + (e.Name.LocalName == "mrow" ? Row([.. e.Elements()]) : Row([e])) + "}";

    private static string One(XElement e)
    {
        var parts = e.Elements().ToList();
        switch (e.Name.LocalName)
        {
            case "mrow" when MathMl.Fence(e) is { } fence:
                return $"left {Bracket(fence.Open, open: true)} {Row(fence.Inside)} right {Bracket(fence.Close, open: false)}";
            case "mrow" or "mstyle":
                return "{" + Row(parts) + "}";
            case "mi" or "mn" or "mtext":
                return Letters(e.Value, e.Name.LocalName);
            case "mo":
                return Operator(e.Value);
            case "mspace":
                return MathMl.Em((string?)e.Attribute("width")) switch { >= 0.9 => "~~", >= 0.4 => "~", > 0 => "`", _ => "" };
            case "mfrac":
                return (string?)e.Attribute("linethickness") is null ? $"{{{Group(parts[0])} over {Group(parts[1])}}}" : $"{{binom {Group(parts[0])} {Group(parts[1])}}}";
            case "msqrt":
                return "sqrt {" + Row(parts) + "}";
            case "mroot":
                return $"nroot {Group(parts[1])} {Group(parts[0])}";
            case "msub":
                return $"{Group(parts[0])}_{Group(parts[1])}";
            case "msup":
                return $"{Group(parts[0])}^{Group(parts[1])}";
            case "msubsup":
                return $"{Group(parts[0])}_{Group(parts[1])}^{Group(parts[2])}";
            case "mover" when Accents.TryGetValue(parts[1].Value.Trim(), out string? accent):
                return $"{accent} {Group(parts[0])}";
            case "mover" when parts[1].Value.Trim() == "⏞":
                return $"{{{Group(parts[0])} overbrace {{}}}}";
            case "munder" when parts[1].Value.Trim() == "⏟":
                return $"{{{Group(parts[0])} underbrace {{}}}}";
            case "mover":
                return $"{Group(parts[0])} csup {Group(parts[1])}";
            case "munder":
                return $"{Group(parts[0])} csub {Group(parts[1])}";
            case "munderover":
                return $"{Group(parts[0])} csub {Group(parts[1])} csup {Group(parts[2])}";
            case "mtable":
                string kind = (string?)e.Attribute("class") ?? "";
                bool aligned = kind.Contains("aligned", StringComparison.Ordinal);
                bool left = kind.Contains("cases", StringComparison.Ordinal) || kind.Contains("left", StringComparison.Ordinal);
                return "matrix {" + string.Join(" ## ", parts.Select(row => string.Join(" # ", row.Elements().Select((cell, i) =>
                    (aligned ? i % 2 == 0 ? "alignr " : "alignl " : left ? "alignl " : "") + "{" + Row([.. cell.Elements()]) + "}")))) + "}";
            default:
                throw new NotSupportedException(e.Name.LocalName);
        }
    }

    private static string Bracket(string text, bool open) => text is "|" ? open ? "lline" : "rline" : text is "‖" ? open ? "ldline" : "rdline"
        : Brackets.TryGetValue(text, out string? name) ? name : throw new NotSupportedException(text);

    private static string Operator(string text)
    {
        string trimmed = text.Trim();
        return trimmed switch
        {
            "" => "",
            "," or ";" => $"\"{trimmed}\"",
            "(" or ")" or "[" or "]" => "\\" + trimmed,
            "′" => "'",
            _ when Names.TryGetValue(trimmed, out string? name) => name,
            _ => Quoted(trimmed),
        };
    }

    private static string Letters(string text, string tag)
    {
        var sb = new StringBuilder();
        foreach (var (letters, style) in MathMl.Split(text))
        {
            string part = style == MathMl.Letters.Double && letters.Length == 1 && "NZQRC".Contains(letters[0]) ? "set" + letters
                : letters.Length == 1 && Names.TryGetValue(letters, out string? name) ? name
                : tag == "mn" ? letters
                : letters.Length == 1 && style.HasFlag(MathMl.Letters.Italic) ? letters
                : Quoted(letters);
            if (style.HasFlag(MathMl.Letters.Bold))
            {
                part = "bold " + part;
            }

            sb.Append(sb.Length > 0 ? " " : "").Append(part);
        }

        return sb.Length == 0 ? "" : "{" + sb + "}";
    }

    private static string Quoted(string text) => "\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
