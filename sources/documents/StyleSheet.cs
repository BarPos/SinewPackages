namespace SinewPlugins.Documents;

/// <summary>A named style of the word processor formats. Distances are in twips, sizes in half points; null is what the style it builds on has.</summary>
public sealed record StyleDef(string Id, string Name)
{
    /// <summary>The style it builds on, or null for Normal itself and for character styles.</summary>
    public string? BasedOn { get; init; } = "Normal";

    /// <summary>The style of the paragraph after, when it is another.</summary>
    public string? Next { get; init; }

    /// <summary>A style for text inside a paragraph.</summary>
    public bool Character { get; init; }

    /// <summary>Whether Word's style gallery shows it.</summary>
    public bool Listed { get; init; } = true;

    /// <summary>left, right, center or both.</summary>
    public string? Align { get; init; }

    public int? Before { get; init; }

    public int? After { get; init; }

    /// <summary>Line spacing in 240ths of a line, or in twips when <see cref="LineExact"/>.</summary>
    public int? Line { get; init; }

    public bool LineExact { get; init; }

    public int? Left { get; init; }

    public int? Right { get; init; }

    /// <summary>How far lines after the first are set in further than the first.</summary>
    public int? Hanging { get; init; }

    public bool KeepNext { get; init; }

    public bool PageBreakBefore { get; init; }

    /// <summary>The heading level, from 0.</summary>
    public int? Outline { get; init; }

    /// <summary>A background behind the paragraph or text, rrggbb.</summary>
    public string? Fill { get; init; }

    /// <summary>A line on the left (a quote) or at the top (the sources): its colour, rrggbb.</summary>
    public string? RuleLeft { get; init; }

    public string? RuleTop { get; init; }

    public int? Tab { get; init; }

    public int? Size { get; init; }

    public bool Bold { get; init; }

    public bool Italic { get; init; }

    public bool Super { get; init; }

    public bool Mono { get; init; }

    public string? Color { get; init; }
}

/// <summary>The styles every word processor format has, so that a document looks the same in each.</summary>
public static class StyleSheet
{
    public const string Ink = "1D1D1F";

    private const string Grey = "5B5B66";

    /// <summary>The body font: one every Word has, unless the document names another.</summary>
    public static string BodyFont(Options o) => o.Font ?? "Cambria";

    public const string CodeFont = "Consolas";

    /// <summary>The styles, each after the one it builds on.</summary>
    public static List<StyleDef> For(Options o)
    {
        int size = (int)Math.Round(o.Size * 2);
        int Times(double factor) => (int)Math.Round(size * factor);
        List<StyleDef> styles =
        [
            new("Normal", "Normal") { BasedOn = null, Align = "both", After = 120, Line = 276, Size = size },
            new("Title", "Title") { Before = 240, After = 120, Align = "center", Bold = true, Color = Ink, Size = Times(1.9), Next = "Normal" },
            new("Subtitle", "Subtitle") { After = 200, Align = "center", Color = Grey, Size = Times(1.3), Next = "Normal" },
            new("Author", "Author") { Before = 120, After = 60, Align = "center", Size = Times(1.1) },
            new("Date", "Date") { After = 360, Align = "center", Color = Grey },
            new("AbstractTitle", "Abstract Title") { KeepNext = true, Before = 120, After = 60, Align = "center", Bold = true, Size = Times(0.9) },
            new("Abstract", "Abstract") { After = 360, Left = 720, Right = 720, Size = Times(0.9) },
        ];
        double[] headings = [1.45, 1.2, 1.05, 1.0, 1.0, 1.0];
        for (int i = 0; i < headings.Length; i++)
        {
            styles.Add(new StyleDef($"Heading{i + 1}", $"heading {i + 1}")
            {
                KeepNext = true, PageBreakBefore = i == 0 && o.Template == "report", Before = i == 0 ? 360 : 240, After = 120, Align = "left",
                Bold = true, Italic = i >= 4, Color = Ink, Size = Times(headings[i]), Next = "Normal", Outline = i,
            });
        }

        styles.Add(new StyleDef("TOCHeading", "TOC Heading") { KeepNext = true, Before = 240, After = 120, Align = "left", Bold = true, Size = Times(1.45), Next = "Normal" });
        for (int i = 0; i < 3; i++)
        {
            styles.Add(new StyleDef($"TOC{i + 1}", $"toc {i + 1}") { After = 60, Left = i * 360, Align = "left", Bold = i == 0, Listed = false });
        }

        styles.AddRange(
        [
            new("TableofFigures", "table of figures") { After = 60, Align = "left", Listed = false },
            new("ListParagraph", "List Paragraph") { After = 60 },
            new("Quote", "Quote") { Left = 567, Right = 567, RuleLeft = "D0D0D6", Color = "3A3A40" },
            new("Code", "Code") { After = 0, Line = 240, Left = 113, Right = 113, Align = "left", Fill = "F5F5F7", Mono = true, Size = Times(0.82) },
            new("CodeEnd", "Code End") { After = 120, Line = 120, LineExact = true, Listed = false },
            new("Equation", "Equation") { Before = 120, After = 120, Align = "left" },
            new("Picture", "Picture") { Before = 240, After = 60, Align = "center" },
            new("Caption", "caption") { After = 240, Align = "center", Size = Times(0.9), Next = "Normal" },
            new("TableCaption", "Table Caption") { KeepNext = true, Before = 240, After = 80, Align = "center", Size = Times(0.9), Next = "Normal" },
            new("TableHeader", "Table Header") { KeepNext = true, Before = 40, After = 40, Line = 240, Align = "left", Size = Times(0.9), Listed = false },
            new("TableText", "Table Text") { Before = 30, After = 30, Line = 240, Align = "left", Size = Times(0.9), Listed = false },
            new("TableNote", "Table Note") { Before = 40, After = 0, Align = "center", Color = Grey, Size = Times(0.78), Listed = false },
            new("AfterTable", "After Table") { After = 120, Line = 120, LineExact = true, Listed = false },
            new("Bibliography", "Bibliography") { Left = 567, Hanging = 567, Tab = 567, Align = "left", Size = Times(0.95) },
            new("SourcesHeading", "Sources Heading") { KeepNext = true, Before = 480, After = 40, Align = "left", RuleTop = "E3E3E8", Bold = true, Color = Grey, Size = Times(0.75) },
            new("Sources", "Sources") { After = 0, Align = "left", Color = Grey, Size = Times(0.75) },
            new("FootnoteText", "footnote text") { After = 0, Line = 240, Size = Times(0.82), Listed = false },
            new("Header", "header") { Align = "right", After = 0, Line = 240, Color = Grey, Size = Times(0.8), Listed = false },
            new("Footer", "footer") { Align = "center", After = 0, Line = 240, Color = Grey, Size = Times(0.8), Listed = false },
            new("FootnoteReference", "footnote reference") { BasedOn = null, Character = true, Super = true, Listed = false },
            new("Hyperlink", "Hyperlink") { BasedOn = null, Character = true, Color = "1F4E9A", Listed = false },
            new("InlineCode", "Inline Code") { BasedOn = null, Character = true, Mono = true, Fill = "F5F5F7", Size = Times(0.88) },
        ]);
        return styles;
    }

    /// <summary>A style with what it takes from the styles it builds on filled in.</summary>
    public static StyleDef Resolved(IReadOnlyDictionary<string, StyleDef> styles, StyleDef style)
    {
        if (style.BasedOn is null)
        {
            return style;
        }

        var under = Resolved(styles, styles[style.BasedOn]);
        return style with
        {
            Align = style.Align ?? under.Align, Before = style.Before ?? under.Before, After = style.After ?? under.After,
            Line = style.Line ?? under.Line, LineExact = style.Line is null ? under.LineExact : style.LineExact,
            Left = style.Left ?? under.Left, Right = style.Right ?? under.Right, Hanging = style.Hanging ?? under.Hanging,
            Size = style.Size ?? under.Size, Color = style.Color ?? under.Color,
        };
    }
}
