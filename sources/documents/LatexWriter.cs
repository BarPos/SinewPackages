using System.Globalization;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a document as LaTeX for journals and universities that ask for it: a .tex file that pdfLaTeX, XeLaTeX and
/// LuaLaTeX take, with its SVG pictures as the pages of one PDF next to it, and the .bib file with biblatex when the
/// style has a biblatex counterpart (otherwise the references are written out as Typst formats them).
/// </summary>
public sealed class LatexWriter
{
    private static readonly Dictionary<string, string> Languages = new(StringComparer.Ordinal)
    {
        ["en"] = "english", ["pl"] = "polish", ["de"] = "ngerman", ["fr"] = "french", ["es"] = "spanish", ["it"] = "italian", ["pt"] = "portuguese",
        ["nl"] = "dutch", ["cs"] = "czech", ["sk"] = "slovak", ["sv"] = "swedish", ["da"] = "danish", ["nb"] = "norsk", ["fi"] = "finnish",
        ["hu"] = "hungarian", ["ro"] = "romanian", ["hr"] = "croatian", ["sl"] = "slovene",
    };

    // citation styles biblatex has as well
    private static readonly Dictionary<string, string> BiblatexStyles = new(StringComparer.Ordinal)
    {
        ["ieee"] = "ieee", ["institute-of-electrical-and-electronics-engineers"] = "ieee", ["apa"] = "apa", ["american-psychological-association"] = "apa",
        ["mla"] = "mla", ["modern-language-association"] = "mla", ["nature"] = "nature",
    };

    private readonly Prepared doc;
    private readonly Options o;
    private readonly Words words;
    private readonly Typeset typeset;
    private readonly string stem;
    private readonly StringBuilder sb = new();
    private readonly Dictionary<SinewPicture, int> pages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string, bool), (int Page, double Descent)> formulaPages = [];
    private readonly bool chapters;
    private readonly string? biblatex;
    private List<string>? held; // the notes of a caption, which LaTeX wants after the figure
    private bool inNote;
    private bool referencesPlaced;

    private LatexWriter(Prepared doc, string stem)
    {
        this.doc = doc;
        this.stem = stem;
        o = doc.Options;
        words = doc.Words;
        typeset = Typeset.Of(doc);
        chapters = o.Template == "report";
        biblatex = doc.Cites && o.Bibliography.All(b => b.EndsWith(".bib", StringComparison.OrdinalIgnoreCase)) ? BiblatexStyles.GetValueOrDefault(o.Style) : null;
    }

    /// <summary>The files to write next to the .tex file, which uses these names.</summary>
    private List<(string Name, byte[] Data)> Files { get; } = [];

    public static (string Text, List<(string Name, byte[] Data)> Files) Write(Prepared doc, string stem)
    {
        var writer = new LatexWriter(doc, stem);
        writer.Pictures();
        writer.Document();
        return (writer.sb.ToString(), writer.Files);
    }

    private string PictureFile => stem + "-pictures.pdf";

    /// <summary>SVG pictures, and formulas LaTeX has no counterpart for, as the pages of one PDF.</summary>
    private void Pictures()
    {
        var pictures = Documents.Pictures.InSvg(doc.Blocks);
        var formulas = MathPictures.In(doc).Where(m => Tex(m.Math, m.Display) is null).ToList();
        if (pictures.Count + formulas.Count == 0)
        {
            return;
        }

        var (markup, files) = Documents.Pictures.Pieces(pictures);
        markup.AddRange(formulas.Select(f => f.Display ? $"$ {f.Math} $" : $"${f.Math}$"));
        if (Typst.Pieces(markup, "pdf", o, o.Size, files) is not [var pdf])
        {
            return;
        }

        Files.Add((PictureFile, pdf));
        for (int i = 0; i < pictures.Count; i++)
        {
            pages[pictures[i]] = i + 1;
        }

        var drawn = MathPictures.Draw(formulas, o, "svg", o.Size);
        for (int i = 0; i < formulas.Count; i++)
        {
            formulaPages[formulas[i]] = (pictures.Count + i + 1, drawn.Of(formulas[i].Math, formulas[i].Display)?.Descent ?? 0);
        }
    }

    private string? Tex(string math, bool display) => typeset.Math(math, display) is { } native ? MathTex.Write(native) : null;

    // ----- document -----

    private void Document()
    {
        Preamble();
        Line("\\begin{document}");
        foreach (var (command, word) in new[]
        {
            ("figurename", words.Figure), ("tablename", words.Table), ("contentsname", words.Contents), ("listfigurename", words.Figures), ("listtablename", words.Tables), ("abstractname", words.Abstract),
        })
        {
            Line($"\\renewcommand{{\\{command}}}{{{Escape(word)}}}");
        }

        Line();
        switch (o.Template)
        {
            case "letter":
                Letter();
                break;
            case "memo":
                Memo();
                break;
            case "invoice":
                break; // its top is a part of the document
            default:
                Title();
                break;
        }

        if (o.Toc)
        {
            Line("\\tableofcontents");
        }

        foreach (string kind in o.Lists)
        {
            ListOf(kind);
        }

        Line((o.Toc || o.Lists.Count > 0) && o.TitlePage ? "\\clearpage" : "");
        Blocks(doc.Blocks, 0);
        if (o.Template == "letter" && o.Signature is { } signature)
        {
            Line("\\vspace{2em}\n\\noindent " + Lines(signature.Split('\n')));
        }

        References();
        if (doc.Sources.Count > 0)
        {
            Line("\\vspace{1.5em}\n{\\noindent\\footnotesize\\textbf{" + Escape(words.Sources) + "}\\\\\n" + Lines(doc.Sources) + "\\par}");
        }

        Line("\\end{document}");
    }

    private void Preamble()
    {
        int size = o.Size < 10.5 ? 10 : o.Size < 11.5 ? 11 : 12;
        var classOptions = new List<string> { size + "pt" };
        if (o.Columns > 1)
        {
            classOptions.Add("twocolumn");
        }

        if (!chapters && o.TitlePage)
        {
            classOptions.Add("titlepage");
        }

        else if (chapters && !o.TitlePage)
        {
            classOptions.Add("notitlepage");
        }

        var (w, h) = o.PaperSize();
        Line("% Written by the Sinew documents plugin.");
        Line($"\\documentclass[{string.Join(",", classOptions)}]{{{(chapters ? "report" : "article")}}}");
        Line($"\\usepackage[paperwidth={Num(w)}mm,paperheight={Num(h)}mm,margin={Num(o.Margin)}mm]{{geometry}}");
        Line("\\usepackage{iftex}");
        Line("\\ifpdftex");
        Line("  \\usepackage[utf8]{inputenc}");
        Line("  \\usepackage[T1]{fontenc}");
        Line("  \\usepackage{lmodern}");
        Line("  \\usepackage{textcomp}");
        Line("\\else");
        Line("  \\usepackage{fontspec}");
        if (o.Font is { } font)
        {
            Line($"  \\setmainfont{{{Escape(font)}}}");
        }

        Line("\\fi");
        if (Languages.TryGetValue(o.Lang, out string? language))
        {
            Line($"\\usepackage[{language}]{{babel}}");
        }

        Line("\\usepackage{amsmath,amssymb}");
        Line("\\usepackage[table]{xcolor}");
        Line("\\usepackage{graphicx}");
        Line("\\usepackage{array,booktabs,longtable}");
        Line("\\usepackage{fancyvrb}");
        Line("\\usepackage{float}");
        Line($"\\floatstyle{{plain}}\n\\newfloat{{listing}}{{htbp}}{{lol}}\n\\floatname{{listing}}{{{Escape(words.Listing)}}}");
        Line("\\usepackage{fancyhdr}");
        if (biblatex is not null)
        {
            Line("\\usepackage{csquotes}");
            Line($"\\usepackage[backend=biber,style={biblatex}]{{biblatex}}");
            for (int i = 0; i < o.Bibliography.Count; i++)
            {
                string name = TypstWriter.BibliographyName(o, i);
                Files.Add((name, File.ReadAllBytes(o.Bibliography[i])));
                Line($"\\addbibresource{{{name}}}");
            }
        }

        Line("\\usepackage[hidelinks]{hyperref}");
        if (o.Title is { } title)
        {
            Line($"\\hypersetup{{pdftitle={{{Escape(title)}}},pdfauthor={{{Escape(string.Join(", ", o.Authors))}}}}}");
        }

        if (chapters)
        {
            // numbered through the document, as in its other formats
            Line("\\counterwithout{figure}{chapter}\n\\counterwithout{table}{chapter}\n\\counterwithout{equation}{chapter}\n\\counterwithout{footnote}{chapter}");
        }

        Line($"\\setcounter{{secnumdepth}}{{{(o.Numbering ? 5 : -2)}}}");
        if (o.Header is null && o.Footer is null)
        {
            Line(o.PageNumbers ? "\\pagestyle{plain}" : "\\pagestyle{empty}");
        }
        else
        {
            Line("\\pagestyle{fancy}\n\\fancyhf{}\n\\renewcommand{\\headrulewidth}{0pt}");
            Line(o.Header is { } header ? $"\\fancyhead[R]{{\\small {Escape(header)}}}" : "");
            Line(o.Footer is { } footer ? $"\\fancyfoot[{(o.PageNumbers ? "L" : "C")}]{{\\small {Escape(footer)}}}" : "");
            Line(o.PageNumbers ? $"\\fancyfoot[{(o.Footer is null ? "C" : "R")}]{{\\small\\thepage}}" : "");
        }

        Line();
    }

    private void Title()
    {
        if (o.Title is not null || o.Authors.Count > 0)
        {
            Line($"\\title{{{Escape(o.Title ?? "")}{(o.Subtitle is { } sub ? $"\\\\[0.4em]\\large {Escape(sub)}" : "")}}}");
            Line($"\\author{{{string.Join(" \\and ", o.Authors.Select(Escape))}}}");
            Line($"\\date{{{Escape(o.Date ?? "")}}}");
            Line("\\maketitle");
        }

        if (o.Abstract is not null)
        {
            Line("\\begin{abstract}");
            Inlines(doc.Abstract);
            Line("\n\\end{abstract}");
        }

        Line();
    }

    private void Letter()
    {
        if (o.From.Count > 0)
        {
            Line("\\begin{flushright}\n" + Lines(o.From) + "\n\\end{flushright}");
        }

        if (o.To.Count > 0)
        {
            Line("\\vspace{1em}\n\\noindent " + Lines(o.To) + "\n");
        }

        if (o.Date is { } date)
        {
            Line("\\begin{flushright}\n" + Escape(date) + "\n\\end{flushright}");
        }

        if ((o.Subject ?? o.Title) is { } subject)
        {
            Line("\\noindent\\textbf{" + Escape(subject) + "}\n");
        }

        Line("\\setlength{\\parindent}{0pt}\\setlength{\\parskip}{0.7em}\n");
    }

    private void Memo()
    {
        Line("\\noindent{\\LARGE\\bfseries " + Escape(o.Title ?? words.Memo) + "}\\\\[0.8em]");
        var rows = doc.MemoRows().ToList();
        if (rows.Count > 0)
        {
            Line("\\begin{tabular}{@{}l@{\\hspace{1.2em}}l@{}}");
            foreach (var (label, value) in rows)
            {
                Line($"\\textbf{{{Escape(label)}:}} & {Escape(value)} \\\\");
            }

            Line("\\end{tabular}");
        }

        Line("\\par\\noindent\\rule{\\linewidth}{0.8pt}\n");
    }

    private void ListOf(string kind) => Line(kind switch
    {
        DocListOf.Figures => "\\listoffigures",
        DocListOf.Tables => "\\listoftables",
        _ => $"\\listof{{listing}}{{{Escape(words.Listings)}}}",
    });

    private void References()
    {
        if (referencesPlaced || !doc.Cites)
        {
            return;
        }

        referencesPlaced = true;
        if (biblatex is not null)
        {
            Line($"\\printbibliography[title={{{Escape(words.References)}}}]\n");
            return;
        }

        bool labelled = typeset.References.Any(e => e.Label is not null);
        Line($"\\{(chapters ? "chapter" : "section")}*{{{Escape(words.References)}}}");
        Line("\\begin{list}{}{" + (labelled ? "\\setlength{\\labelwidth}{2em}\\setlength{\\leftmargin}{2.5em}" : "\\setlength{\\leftmargin}{2em}\\setlength{\\itemindent}{-2em}") + "\\setlength{\\itemsep}{0.3em}}");
        foreach (var entry in typeset.References)
        {
            sb.Append(entry.Label is { } label ? $"\\item[{{{Escape(label)}}}] " : "\\item ").Append($"\\hypertarget{{bib-{Name(entry.Key)}}}{{}}");
            Rich(entry.Text);
            Line();
        }

        Line("\\end{list}\n");
    }

    // ----- blocks -----

    private void Blocks(IEnumerable<DocBlock> blocks, int depth)
    {
        foreach (var block in blocks)
        {
            Block(block, depth);
        }
    }

    private void Block(DocBlock block, int depth)
    {
        switch (block)
        {
            case DocParagraph p:
                Inlines(p.Inlines);
                Line("\n");
                break;
            case DocSection s:
                string[] levels = ["section", "subsection", "subsubsection", "paragraph", "subparagraph"];
                string command = chapters ? depth == 0 ? "chapter" : levels[Math.Min(depth - 1, 4)] : levels[Math.Min(depth, 4)];
                Line($"\\{command}{{{Escape(s.Title)}}}{Label(s.Label)}\n");
                Blocks(s.Blocks, depth + 1);
                break;
            case DocList l:
                string list = l.Ordered ? "enumerate" : "itemize";
                Line($"\\begin{{{list}}}");
                foreach (var item in l.Items)
                {
                    sb.Append("\\item ");

                    // a text that starts with [ would be read as the item's label
                    if (item is [DocParagraph { Inlines: [DocText { Text: ['[', ..] }, ..] }, ..])
                    {
                        sb.Append("{}");
                    }

                    Blocks(item, depth);
                    TrimEnd();
                    Line();
                }

                Line($"\\end{{{list}}}\n");
                break;
            case DocCode c when inNote:
                Line($"\\texttt{{{Escape(c.Code)}}}");
                break;
            case DocCode c:
                Code(c);
                break;
            case DocMath m:
                Equation(m);
                break;
            case DocQuote q:
                Line("\\begin{quote}");
                Blocks(q.Blocks, depth);
                TrimEnd();
                Line("\n\\end{quote}\n");
                break;
            case DocImage i:
                Line("\\begin{center}\n" + Image(i.Picture) + "\n\\end{center}\n");
                break;
            case DocFigure f:
                Figure(f, depth);
                break;
            case DocTable t:
                Table(t, t.Title is null ? null : [new DocText(t.Title)], doc.Numbers.Of(t) is not null, t.Label);
                break;
            case DocSides sides:
                foreach (var (left, right) in sides.Rows)
                {
                    Line($"\\noindent\\begin{{minipage}}[t]{{0.57\\linewidth}}\\raggedright\n{Side(left)}\n\\end{{minipage}}\\hfill\\begin{{minipage}}[t]{{0.4\\linewidth}}\\raggedright\n{Side(right)}\n\\end{{minipage}}\\par\\vspace{{2em}}\n");
                }

                break;
            case DocRaw { Format: "latex" } raw:
                Line(raw.Text + "\n");
                break;
            case DocRaw raw:
                Line($"\\emph{{{Escape(Prepared.OnlyIn(raw))}}}\n");
                break;
            case DocPageBreak:
                Line("\\newpage\n");
                break;
            case DocContents:
                Line("\\tableofcontents\n");
                break;
            case DocListOf list2:
                ListOf(list2.Kind);
                break;
            case DocReferences:
                References();
                break;
            case DocAppendix when depth == 0:
                Line("\\appendix\n");
                break;
        }
    }

    private static string Side(IReadOnlyList<DocSideLine> lines) => lines.Count == 0 ? "\\mbox{}" : string.Join("\\\\\n", lines.Select(l => l.Kind switch
    {
        "title" => $"{{\\huge\\bfseries {Escape(l.Text)}}}",
        "label" => $"{{\\small\\color{{gray}}{Escape(l.Text)}}}",
        _ => $"{{}}{Escape(l.Text)}",
    }));

    private void Code(DocCode c)
    {
        Line("\\begin{Verbatim}[commandchars=\\\\\\{\\},fontsize=\\small,xleftmargin=0.6em]");
        foreach (var line in typeset.Code(c))
        {
            foreach (var run in line)
            {
                string text = Verbatim(run.Text);
                text = run.Bold ? $"\\textbf{{{text}}}" : text;
                text = run.Italic ? $"\\textit{{{text}}}" : text;
                sb.Append(run.Color is { } color ? $"\\textcolor[HTML]{{{color.TrimStart('#').ToUpperInvariant()}}}{{{text}}}" : text);
            }

            Line();
        }

        Line("\\end{Verbatim}\n");
    }

    private void Equation(DocMath m)
    {
        if (Tex(m.Math, display: true) is { } tex)
        {
            Line(m.Label is null ? $"\\[\n{tex}\n\\]\n" : $"\\begin{{equation}}{Label(m.Label)}\n{tex}\n\\end{{equation}}\n");
        }
        else if (formulaPages.TryGetValue((m.Math.Trim(), true), out var page))
        {
            string picture = $"\\vcenter{{\\hbox{{\\includegraphics[page={page.Page}]{{{PictureFile}}}}}}}";
            Line(m.Label is null ? $"\\[\n{picture}\n\\]\n" : $"\\begin{{equation}}{Label(m.Label)}\n{picture}\n\\end{{equation}}\n");
        }
        else
        {
            Line($"\\begin{{center}}\\texttt{{{Escape(m.Math.Trim())}}}\\end{{center}}\n");
        }
    }

    private void Figure(DocFigure f, int depth)
    {
        if (f.Body is DocTable table)
        {
            Table(table, f.Caption ?? (table.Title is null ? null : [new DocText(table.Title)]), numbered: true, f.Label ?? table.Label);
            return;
        }

        string kind = f.Body is DocCode ? "listing" : "figure";
        Line($"\\begin{{{kind}}}[htbp]{(kind == "figure" ? "\n\\centering" : "")}");
        if (f.Body is DocImage image)
        {
            Line(Image(image.Picture));
        }
        else
        {
            Block(f.Body, depth);
        }

        var notes = Caption(f.Caption, f.Label);
        Line($"\\end{{{kind}}}");
        notes.ForEach(Line);
        Line();
    }

    /// <summary>A caption and its label; returns the footnotes to write after the figure.</summary>
    private List<string> Caption(IReadOnlyList<DocInline>? caption, string? label, string end = "")
    {
        var before = held;
        held = [];
        var notes = Prepared.WithoutNotes(caption ?? []);
        sb.Append("\\caption[");
        sb.Append('{');
        Inlines(notes);
        sb.Append("}]{");
        Inlines(caption ?? []);
        Line("}" + Label(label) + end);
        var result = held;
        held = before;
        return result;
    }

    private string Image(SinewPicture picture)
    {
        double points = picture.Width * 0.75, available = FlowBuilder.TextWidth(o) / 20.0;
        string width = points <= 0 || points > available ? "\\linewidth" : Num(points) + "bp";
        if (picture.Mime == SinewPicture.Svg)
        {
            return pages.TryGetValue(picture, out int page) ? $"\\includegraphics[page={page},width={width}]{{{PictureFile}}}" : $"[{Escape(picture.Alt ?? "SVG")}]";
        }

        string name = $"{stem}-{Files.Count + 1}.{(picture.Mime == "image/jpeg" ? "jpg" : "png")}";
        Files.Add((name, picture.Data));
        return $"\\includegraphics[width={width}]{{{name}}}";
    }

    private void Table(DocTable t, IReadOnlyList<DocInline>? caption, bool numbered, string? label)
    {
        // a table that may not fit on a page breaks across pages, which a float cannot
        bool longer = t.Rows.Count > 30 && o.Columns == 1;
        bool wide = o.WideTables && !longer;
        string spec = (wide ? "@{\\extracolsep{\\fill}}" : "@{}") + string.Concat(Columns(t)) + "@{}", kind = wide ? "tabular*" : "tabular", begin = $"\\begin{{{kind}}}{(wide ? "{\\linewidth}" : "")}{{{spec}}}";
        List<string> notes = [];
        if (longer)
        {
            Line($"{{\\small\n\\begin{{longtable}}{{{spec}}}");
            if (numbered)
            {
                notes = Caption(caption, label, "\\\\");
            }
        }
        else if (numbered)
        {
            Line("\\begin{table}[htbp]\n\\centering");
            notes = Caption(caption, label);
            Line($"{Under(t)}\\small\n{begin}");
        }
        else
        {
            Line($"\\begin{{center}}\n\\small\n{begin}");
        }

        Line("\\toprule");
        int n = t.Columns.Count;
        foreach (int level in (t.Spanners ?? []).Select(s => s.Level).Distinct().OrderDescending())
        {
            var cells = new List<string>();
            var rules = new StringBuilder();
            int column = 0;
            foreach (var s in t.Spanners!.Where(s => s.Level == level).OrderBy(s => s.First))
            {
                cells.AddRange(Enumerable.Repeat("", s.First - column));
                cells.Add($"\\multicolumn{{{s.Last - s.First + 1}}}{{c}}{{{Escape(s.Label)}}}");
                rules.Append(CultureInfo.InvariantCulture, $"\\cmidrule(lr){{{s.First + 1}-{s.Last + 1}}}");
                column = s.Last + 1;
            }

            cells.AddRange(Enumerable.Repeat("", n - column));
            Line(string.Join(" & ", cells) + " \\\\ " + rules);
        }

        Line(string.Join(" & ", t.Columns.Select(c => c.Align == "right" ? $"\\multicolumn{{1}}{{r{(c == t.Columns[^1] ? "@{}" : "")}}}{{\\textbf{{{Escape(c.Label)}}}}}" : $"\\textbf{{{Escape(c.Label)}}}")) + " \\\\");
        Line(longer ? "\\midrule\\endhead" : "\\midrule");
        foreach (var row in t.Rows)
        {
            if (row.Kind is "total" or "subtotal")
            {
                Line("\\midrule");
            }

            var cells = new List<string>();
            int column = 0;
            foreach (var cell in row.Cells)
            {
                cells.Add(Cell(cell, row.Kind, column < n ? t.Columns[column].Align : "left", column, n));
                column += Math.Max(1, cell.Span);
            }

            string text = string.Join(" & ", cells);
            Line((text.StartsWith('[') ? "{}" : "") + text + " \\\\");
        }

        Line("\\bottomrule");
        string under = string.Join("\\\\\n", (t.Notes ?? []).Select(Escape).Concat(t.Source is { } source ? [$"\\emph{{{Escape(words.Source)}:}} {Escape(source)}"] : []));
        string below = under.Length == 0 ? "" : $"\\par\\vspace{{0.3em}}{{\\footnotesize {under}\\par}}";
        Line(longer ? "\\end{longtable}" + (below.Length == 0 ? "" : $"\\vspace{{-1em}}\\begin{{center}}{below}\\end{{center}}") + "}"
            : $"\\end{{{kind}}}" + below + (numbered ? "\n\\end{table}" : "\n\\end{center}"));
        notes.ForEach(Line);
        Line();
    }

    private static string Under(DocTable t) => t.Subtitle is { } subtitle ? $"{{\\small {Escape(subtitle)}\\par}}\\vspace{{0.4em}}\n" : "";

    /// <summary>The columns: long texts wrap when the table would be wider than the page.</summary>
    private IEnumerable<string> Columns(DocTable t)
    {
        var chars = t.Columns.Select((c, i) => Math.Max(c.Label.Length, t.Rows.Where(r => r.Cells.Count == t.Columns.Count).Select(r => r.Cells[i].Text.Length).DefaultIfEmpty(0).Max())).ToList();
        double each = o.Size * 0.47, gap = 12;
        double available = FlowBuilder.TextWidth(o) / 20.0 - (chars.Count - 1) * gap;
        double total = chars.Sum(c => c * each);
        double fixedWidth = chars.Where(c => c <= 18).Sum(c => c * each);
        for (int i = 0; i < chars.Count; i++)
        {
            string align = t.Columns[i].Align;
            if (total > available && chars[i] > 18)
            {
                double width = Math.Max(40, Math.Max(available - fixedWidth, available / 3) * chars[i] * each / Math.Max(1, total - fixedWidth));
                yield return $">{{\\{(align == "right" ? "raggedleft" : align == "center" ? "centering" : "raggedright")}\\arraybackslash}}p{{{Num(width)}pt}}";
            }
            else
            {
                yield return align switch { "right" => "r", "center" => "c", _ => "l" };
            }
        }
    }

    private static string Cell(DocCell cell, string kind, string align, int column, int columns)
    {
        var style = cell.Style;
        string text = Escape(cell.Text);
        text = style?.Bold == true || kind is "group" or "total" or "subtotal" ? $"\\textbf{{{text}}}" : text;
        text = style?.Italic == true ? $"\\emph{{{text}}}" : text;
        text = Hex(style?.Color) is { } color ? $"\\textcolor[HTML]{{{color}}}{{{text}}}" : text;
        text = style?.Bar is double bar ? $"\\textcolor[HTML]{{6AABF1}}{{\\rule{{{Num(Math.Clamp(bar, 0, 1) * 40)}pt}}{{0.6em}}}}\\hspace{{{Num((1 - Math.Clamp(bar, 0, 1)) * 40 + 3)}pt}}{text}" : text;
        text = Hex(style?.Background) is { } fill ? $"\\cellcolor[HTML]{{{fill}}}{text}" : text;
        string wanted = style?.Align ?? align;
        return cell.Span > 1 || wanted != align
            ? $"\\multicolumn{{{Math.Max(1, cell.Span)}}}{{{(column == 0 ? "@{}" : "")}{wanted switch { "right" => "r", "center" => "c", _ => "l" }}{(column + Math.Max(1, cell.Span) >= columns ? "@{}" : "")}}}{{{text}}}"
            : text;
    }

    private static string? Hex(string? color) => color is null || !color.StartsWith('#') || !color[1..].All(char.IsAsciiHexDigit) ? null
        : color.Length == 7 ? color[1..].ToUpperInvariant() : color.Length == 4 ? string.Concat(color[1..].Select(c => $"{c}{c}")).ToUpperInvariant() : null;

    // ----- inlines -----

    private void Inlines(IEnumerable<DocInline> inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case DocText t:
                    sb.Append(Escape(t.Text));
                    break;
                case DocStrong s:
                    Wrapped("\\textbf{", s.Inlines);
                    break;
                case DocEmphasis e:
                    Wrapped("\\emph{", e.Inlines);
                    break;
                case DocInlineCode c:
                    sb.Append("\\texttt{").Append(Escape(c.Code)).Append('}');
                    break;
                case DocLink l:
                    Wrapped($"\\href{{{Url(l.Url)}}}{{", l.Inlines);
                    break;
                case DocInlineMath m when Tex(m.Math, display: false) is { } tex:
                    sb.Append("\\(").Append(tex).Append("\\)");
                    break;
                case DocInlineMath m when formulaPages.TryGetValue((m.Math.Trim(), false), out var page):
                    sb.Append(CultureInfo.InvariantCulture, $"\\raisebox{{-{Num(page.Descent)}bp}}{{\\includegraphics[page={page.Page}]{{{PictureFile}}}}}");
                    break;
                case DocInlineMath m:
                    sb.Append("\\texttt{").Append(Escape(m.Math.Trim())).Append('}');
                    break;
                case DocRef r:
                    // LaTeX knows the number, the plugin the word before it
                    string text = doc.Numbers.Labels[r.Label].Text;
                    int split = text.LastIndexOf(' ');
                    sb.Append(text.StartsWith('“') || split < 0
                        ? $"\\hyperref[{Name(r.Label)}]{{{Escape(text)}}}"
                        : $"\\hyperref[{Name(r.Label)}]{{{Escape(text[..split])}~\\ref*{{{Name(r.Label)}}}}}");
                    break;
                case DocCites c when biblatex is not null:
                    sb.Append("\\autocite{").Append(string.Join(',', c.Keys)).Append('}');
                    break;
                case DocCites c:
                    var (cited, note) = typeset.Cite(c);
                    if (note)
                    {
                        Note(() => Rich(cited));
                    }
                    else
                    {
                        Rich(cited);
                    }

                    break;
                case DocFootnote f:
                    Note(() => Blocks(f.Blocks, 4));
                    break;
            }
        }
    }

    private void Wrapped(string open, IEnumerable<DocInline> inlines)
    {
        sb.Append(open);
        Inlines(inlines);
        sb.Append('}');
    }

    private void Note(Action write)
    {
        if (inNote)
        {
            sb.Append(" (");
            write();
            TrimEnd();
            sb.Append(')');
            return;
        }

        int start = sb.Length;
        inNote = true;
        write();
        inNote = false;
        TrimEnd();
        string note = sb.ToString(start, sb.Length - start);
        sb.Length = start;
        if (held is null)
        {
            sb.Append("\\footnote{").Append(note).Append('}');
        }
        else
        {
            sb.Append("\\protect\\footnotemark{}");
            held.Add($"\\footnotetext{{{note}}}");
        }
    }

    private void Rich(IReadOnlyList<RichText> runs)
    {
        foreach (var run in runs)
        {
            string text = Escape(run.Text);
            text = run.Bold ? $"\\textbf{{{text}}}" : text;
            text = run.Italic ? $"\\emph{{{text}}}" : text;
            text = run.Super ? $"\\textsuperscript{{{text}}}" : text;
            sb.Append(run.Url is { } url ? $"\\href{{{Url(url)}}}{{{text}}}" : run.Key is { } key ? $"\\hyperlink{{bib-{Name(key)}}}{{{text}}}" : text);
        }
    }

    private static string Url(string url) => url.Replace("\\", "/", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("#", "\\#", StringComparison.Ordinal)
        .Replace("&", "\\&", StringComparison.Ordinal).Replace("{", "\\%7B", StringComparison.Ordinal).Replace("}", "\\%7D", StringComparison.Ordinal);

    private static string Lines(IEnumerable<string> lines) => string.Join("\\\\\n", lines.Select(Escape));

    private static string Label(string? label) => label is null ? "" : $"\\label{{{Name(label)}}}";

    private static string Name(string label) => new([.. label.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or ':' or '.' ? c : '-')]);

    /// <summary>Text as LaTeX that shows it as written.</summary>
    public static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            sb.Append(c switch
            {
                '\\' => "\\textbackslash{}",
                '{' => "\\{",
                '}' => "\\}",
                '$' or '&' or '#' or '%' or '_' => "\\" + c,
                '^' => "\\textasciicircum{}",
                '~' => "\\textasciitilde{}",
                '"' => "\\textquotedbl{}",
                '`' => "\\textasciigrave{}",
                '\'' => "\\textquotesingle{}",
                '-' when i + 1 < text.Length && text[i + 1] == '-' => "-{}",
                '\n' or '\t' => " ",
                '\u00A0' => "~",
                '\u2009' or '\u202F' => "\\,",
                '\u2002' => "\\enspace{}",
                '\u2003' => "\\quad{}",
                '\u200B' or '\u2060' or '\uFEFF' => "",
                < ' ' => "",
                > '\u024F' when MathTex.Symbols.TryGetValue(c.ToString(), out string? symbol) => $"\\ensuremath{{{symbol}}}",
                _ => c.ToString(),
            });
        }

        // an apostrophe between letters is one, not a quotation mark of a program
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"(?<=\w)\\textquotesingle\{\}(?=\w)", "'");
    }

    private static string Verbatim(string text) => text.Replace("\\", "\\textbackslash\u0001\u0002", StringComparison.Ordinal).Replace("{", "\\{", StringComparison.Ordinal)
        .Replace("}", "\\}", StringComparison.Ordinal).Replace('\u0001', '{').Replace('\u0002', '}').Replace("\t", "    ", StringComparison.Ordinal);

    private static string Num(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);

    private void Line(string text = "") => sb.Append(text).Append('\n');

    private void TrimEnd()
    {
        while (sb.Length > 0 && char.IsWhiteSpace(sb[^1]))
        {
            sb.Length--;
        }
    }
}
