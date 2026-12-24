using System.Text;
using System.Xml.Linq;

namespace SinewPlugins.Documents;

/// <summary>Turns MathML into LaTeX maths, for .tex files.</summary>
public static class MathTex
{
    public static readonly IReadOnlyDictionary<string, string> Symbols = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["α"] = "\\alpha", ["β"] = "\\beta", ["γ"] = "\\gamma", ["δ"] = "\\delta", ["ε"] = "\\varepsilon", ["ϵ"] = "\\epsilon", ["ζ"] = "\\zeta",
        ["η"] = "\\eta", ["θ"] = "\\theta", ["ϑ"] = "\\vartheta", ["ι"] = "\\iota", ["κ"] = "\\kappa", ["ϰ"] = "\\varkappa", ["λ"] = "\\lambda",
        ["μ"] = "\\mu", ["ν"] = "\\nu", ["ξ"] = "\\xi", ["ο"] = "o", ["π"] = "\\pi", ["ϖ"] = "\\varpi", ["ρ"] = "\\rho", ["ϱ"] = "\\varrho",
        ["σ"] = "\\sigma", ["ς"] = "\\varsigma", ["τ"] = "\\tau", ["υ"] = "\\upsilon", ["φ"] = "\\varphi", ["ϕ"] = "\\phi", ["χ"] = "\\chi",
        ["ψ"] = "\\psi", ["ω"] = "\\omega", ["Γ"] = "\\Gamma", ["Δ"] = "\\Delta", ["Θ"] = "\\Theta", ["Λ"] = "\\Lambda", ["Ξ"] = "\\Xi",
        ["Π"] = "\\Pi", ["Σ"] = "\\Sigma", ["Υ"] = "\\Upsilon", ["Φ"] = "\\Phi", ["Ψ"] = "\\Psi", ["Ω"] = "\\Omega", ["Α"] = "A", ["Β"] = "B",
        ["Ε"] = "E", ["Ζ"] = "Z", ["Η"] = "H", ["Ι"] = "I", ["Κ"] = "K", ["Μ"] = "M", ["Ν"] = "N", ["Ο"] = "O", ["Ρ"] = "P", ["Τ"] = "T", ["Χ"] = "X",
        ["∂"] = "\\partial", ["∇"] = "\\nabla", ["∞"] = "\\infty", ["ı"] = "\\imath", ["ȷ"] = "\\jmath", ["ℓ"] = "\\ell", ["ℏ"] = "\\hbar", ["ℎ"] = "h",
        ["∅"] = "\\varnothing", ["∀"] = "\\forall", ["∃"] = "\\exists", ["∄"] = "\\nexists", ["¬"] = "\\neg", ["∧"] = "\\wedge", ["∨"] = "\\vee",
        ["∑"] = "\\sum", ["∏"] = "\\prod", ["∐"] = "\\coprod", ["∫"] = "\\int", ["∬"] = "\\iint", ["∭"] = "\\iiint", ["∮"] = "\\oint",
        ["⋃"] = "\\bigcup", ["⋂"] = "\\bigcap", ["⋁"] = "\\bigvee", ["⋀"] = "\\bigwedge", ["⨁"] = "\\bigoplus", ["⨂"] = "\\bigotimes",
        ["−"] = "-", ["±"] = "\\pm", ["∓"] = "\\mp", ["×"] = "\\times", ["÷"] = "\\div", ["⋅"] = "\\cdot", ["·"] = "\\cdot", ["∗"] = "*", ["∘"] = "\\circ",
        ["•"] = "\\bullet", ["⊕"] = "\\oplus", ["⊗"] = "\\otimes", ["⊙"] = "\\odot", ["∖"] = "\\setminus", ["∪"] = "\\cup", ["∩"] = "\\cap", ["⋆"] = "\\star",
        ["≤"] = "\\le", ["≥"] = "\\ge", ["≠"] = "\\ne", ["≈"] = "\\approx", ["≡"] = "\\equiv", ["∼"] = "\\sim", ["≃"] = "\\simeq", ["≅"] = "\\cong",
        ["∝"] = "\\propto", ["≪"] = "\\ll", ["≫"] = "\\gg", ["≺"] = "\\prec", ["≻"] = "\\succ", ["≔"] = ":=", ["∈"] = "\\in", ["∉"] = "\\notin", ["∋"] = "\\ni",
        ["⊂"] = "\\subset", ["⊃"] = "\\supset", ["⊆"] = "\\subseteq", ["⊇"] = "\\supseteq", ["∣"] = "\\mid", ["∥"] = "\\parallel", ["⊥"] = "\\perp", ["⟂"] = "\\perp",
        ["→"] = "\\to", ["←"] = "\\leftarrow", ["↔"] = "\\leftrightarrow", ["⇒"] = "\\Rightarrow", ["⇐"] = "\\Leftarrow", ["⇔"] = "\\Leftrightarrow",
        ["↦"] = "\\mapsto", ["⟶"] = "\\longrightarrow", ["↑"] = "\\uparrow", ["↓"] = "\\downarrow", ["…"] = "\\ldots", ["⋯"] = "\\cdots", ["⋮"] = "\\vdots",
        ["⋱"] = "\\ddots", ["′"] = "\\prime", ["″"] = "\\prime\\prime", ["‴"] = "\\prime\\prime\\prime", ["∠"] = "\\angle", ["△"] = "\\triangle", ["°"] = "{}^\\circ",
        ["{"] = "\\{", ["}"] = "\\}", ["‖"] = "\\|", ["⌊"] = "\\lfloor", ["⌋"] = "\\rfloor", ["⌈"] = "\\lceil", ["⌉"] = "\\rceil", ["⟨"] = "\\langle", ["⟩"] = "\\rangle",
        ["%"] = "\\%", ["#"] = "\\#", ["&"] = "\\&", ["$"] = "\\$", ["_"] = "\\_", ["\\"] = "\\backslash", [" "] = "\\ ", ["\u00A0"] = "\\ ", ["\u2009"] = "\\,", ["ø"] = "\\o",
    };

    private static readonly HashSet<string> Functions =
    [
        "sin", "cos", "tan", "cot", "sec", "csc", "arcsin", "arccos", "arctan", "sinh", "cosh", "tanh", "coth", "log", "ln", "lg", "exp",
        "lim", "max", "min", "sup", "inf", "det", "dim", "ker", "deg", "gcd", "arg", "hom", "Pr",
    ];

    private static readonly Dictionary<string, string> Accents = new(StringComparer.Ordinal)
    {
        ["\u0302"] = "hat", ["^"] = "hat", ["\u0303"] = "tilde", ["~"] = "tilde", ["\u0304"] = "bar", ["¯"] = "bar", ["‾"] = "overline", ["\u0305"] = "overline",
        ["\u20D7"] = "vec", ["→"] = "overrightarrow", ["\u0307"] = "dot", ["\u0308"] = "ddot", ["\u030C"] = "check", ["\u0301"] = "acute", ["\u0300"] = "grave",
        ["\u0306"] = "breve", ["⏞"] = "overbrace",
    };

    /// <summary>The formula as LaTeX, without the dollar signs, or null when a part of it has no counterpart.</summary>
    public static string? Write(XElement math)
    {
        try
        {
            var children = math.Elements().ToList();
            if (children is [{ Name.LocalName: "mtable" } table] && ((string?)table.Attribute("class") ?? "").Contains("multiline-equation", StringComparison.Ordinal))
            {
                return "\\begin{aligned}\n" + Rows(table) + "\n\\end{aligned}";
            }

            return Row(children).Trim();
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static string Row(IEnumerable<XElement> elements)
    {
        var sb = new StringBuilder();
        foreach (var e in elements)
        {
            string part = One(e);

            // a command's name must not run into a letter after it
            if (sb.Length > 0 && part.Length > 0 && char.IsAsciiLetter(part[0]) && EndsInCommand(sb))
            {
                sb.Append(' ');
            }

            sb.Append(part);
        }

        return sb.ToString();
    }

    private static bool EndsInCommand(StringBuilder sb)
    {
        int i = sb.Length - 1;
        while (i >= 0 && char.IsAsciiLetter(sb[i]))
        {
            i--;
        }

        return i >= 0 && i < sb.Length - 1 && sb[i] == '\\';
    }

    private static string Group(XElement e) => "{" + (e.Name.LocalName == "mrow" && MathMl.Fence(e) is null ? Row(e.Elements()) : One(e)) + "}";

    private static string One(XElement e)
    {
        var parts = e.Elements().ToList();
        switch (e.Name.LocalName)
        {
            case "mo" when MathMl.IsFunctionName(e):
                return Functions.Contains(e.Value) ? "\\" + e.Value : $"\\operatorname{{{Plain(e.Value)}}}";
            case "mi" or "mn" or "mo":
                return Text(e.Value);
            case "mtext":
                return $"\\text{{{LatexWriter.Escape(e.Value)}}}";
            case "mspace":
                return MathMl.Em((string?)e.Attribute("width")) switch
                {
                    <= 0 => "",
                    < 0.2 => "\\,",
                    < 0.25 => "\\:",
                    < 0.5 => "\\;",
                    < 1.5 => "\\quad ",
                    _ => "\\qquad ",
                };
            case "mrow" when MathMl.Fence(e) is { } fence:
                if (fence.Inside is [{ Name.LocalName: "mtable" } table])
                {
                    string kind = (string?)table.Attribute("class") ?? "";
                    string environment = kind.Contains("cases", StringComparison.Ordinal) && fence is { Open: "{", Close: "" } ? "cases" : (fence.Open, fence.Close) switch
                    {
                        ("(", ")") => "pmatrix",
                        ("[", "]") => "bmatrix",
                        ("{", "}") => "Bmatrix",
                        ("|", "|") => "vmatrix",
                        ("‖", "‖") => "Vmatrix",
                        _ => "",
                    };
                    if (environment.Length > 0)
                    {
                        return $"\\begin{{{environment}}}{Rows(table)}\\end{{{environment}}}";
                    }
                }

                return $"\\left{Text(fence.Open)} {Row(fence.Inside)} \\right{(fence.Close.Length == 0 ? "." : Text(fence.Close))}";
            case "mrow" or "mstyle" or "mpadded" or "math":
                return Row(parts);
            case "msup":
                return Base(parts[0]) + "^" + Group(parts[1]);
            case "msub":
                return Base(parts[0]) + "_" + Group(parts[1]);
            case "msubsup":
                return Base(parts[0]) + "_" + Group(parts[1]) + "^" + Group(parts[2]);
            case "mfrac":
                return ((string?)e.Attribute("linethickness") is "0" or "0em" ? "\\genfrac{}{}{0pt}{}" : "\\frac") + Group(parts[0]) + Group(parts[1]);
            case "msqrt":
                return "\\sqrt{" + Row(parts) + "}";
            case "mroot":
                return $"\\sqrt[{Row([parts[1]])}]" + Group(parts[0]);
            case "mover":
                return Accents.TryGetValue(parts[1].Value.Trim(), out string? accent)
                    ? "\\" + Wide(accent, parts[0]) + Group(parts[0])
                    : Limits(parts[0]) is { } over ? over + "^" + Group(parts[1])
                    : parts[0].Descendants().Any(d => d.Value == "⏞") ? One(parts[0]) + "^" + Group(parts[1])
                    : "\\overset" + Group(parts[1]) + Group(parts[0]);
            case "munder":
                return parts[1].Value.Trim() == "⏟" ? "\\underbrace" + Group(parts[0])
                    : parts[1].Value.Trim() is "_" or "\u0332" or "‾" ? "\\underline" + Group(parts[0])
                    : Limits(parts[0]) is { } under ? under + "_" + Group(parts[1])
                    : parts[0].Descendants().Any(d => d.Value == "⏟") ? One(parts[0]) + "_" + Group(parts[1])
                    : "\\underset" + Group(parts[1]) + Group(parts[0]);
            case "munderover":
                return Limits(parts[0]) is { } both ? both + "_" + Group(parts[1]) + "^" + Group(parts[2])
                    : "\\underset" + Group(parts[1]) + "{\\overset" + Group(parts[2]) + Group(parts[0]) + "}";
            case "mtable":
                return "\\begin{matrix}" + Rows(e) + "\\end{matrix}";
            default:
                throw new NotSupportedException(e.Name.LocalName);
        }
    }

    /// <summary>What an index goes on: a single symbol as it is, anything longer in braces.</summary>
    private static string Base(XElement e) => e.Name.LocalName is "mi" or "mn" or "mo" ? One(e) : MathMl.Fence(e) is not null ? One(e) : Group(e);

    /// <summary>An operator that takes its limits under and over it, or null.</summary>
    private static string? Limits(XElement e)
    {
        if (e.Name.LocalName != "mo")
        {
            return null;
        }

        string text = e.Value.Trim();
        return MathMl.IsLargeOperator(text) ? One(e) + "\\limits"
            : MathMl.IsFunctionName(e) ? (Functions.Contains(text) ? "\\" + text : $"\\operatorname*{{{Plain(text)}}}")
            : null;
    }

    private static string Wide(string accent, XElement on) => accent is "hat" or "tilde" && on.Name.LocalName == "mrow" ? "wide" + accent
        : accent == "bar" && on.Name.LocalName == "mrow" ? "overline" : accent;

    private static string Rows(XElement table)
        => string.Join(" \\\\ ", table.Elements("mtr").Select(r => string.Join(" & ", r.Elements("mtd").Select(c => Row(c.Elements())))));

    private static string Plain(string text) => text.Replace("\u2009", "\\,", StringComparison.Ordinal).Replace(" ", "\\ ", StringComparison.Ordinal);

    private static string Text(string text)
    {
        var sb = new StringBuilder();
        foreach (var (part, style) in MathMl.Split(text))
        {
            string inner = string.Concat(part.EnumerateRunes().Select(r => Symbol(r.ToString())));
            string wrap = (style & ~MathMl.Letters.Italic) switch
            {
                MathMl.Letters.Plain when style == MathMl.Letters.Plain && part.All(char.IsAsciiLetter) => "\\mathrm",
                MathMl.Letters.Plain => "",
                MathMl.Letters.Bold => style.HasFlag(MathMl.Letters.Italic) || !part.All(char.IsAscii) ? "\\boldsymbol" : "\\mathbf",
                MathMl.Letters.Double => "\\mathbb",
                var s when s.HasFlag(MathMl.Letters.Script) => "\\mathcal",
                var s when s.HasFlag(MathMl.Letters.Fraktur) => "\\mathfrak",
                var s when s.HasFlag(MathMl.Letters.Sans) => "\\mathsf",
                _ => "\\mathtt",
            };
            if (sb.Length > 0 && inner.Length > 0 && char.IsAsciiLetter(inner[0]) && wrap.Length == 0 && EndsInCommand(sb))
            {
                sb.Append(' ');
            }

            sb.Append(wrap.Length > 0 ? $"{wrap}{{{inner}}}" : inner);
        }

        return sb.ToString();
    }

    private static string Symbol(string symbol) => Symbols.TryGetValue(symbol, out string? tex) ? tex + (char.IsAsciiLetter(tex[^1]) && tex[0] == '\\' ? " " : "")
        : symbol.Length == 1 && symbol[0] is > ' ' and < (char)127 ? symbol
        : throw new NotSupportedException(symbol);
}
