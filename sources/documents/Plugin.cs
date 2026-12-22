using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Typesets reports and other values as documents: <c>report | save "out/report.pdf" with { template: "article" }</c>.
/// PDF goes through the bundled Typst; Word, HTML and Typst markup are written here.
/// </summary>
public sealed class Plugin : ISinewPlugin
{
    public string Name => "documents";

    public void Register(IPluginRegistry registry)
    {
        registry.AddRenderer(new Renderer("pdf", (doc, path) => Typst.Pdf(doc, path)));
        registry.AddRenderer(new Renderer("typ", TypstFiles));
        registry.AddRenderer(new Renderer("html", (doc, path) => File.WriteAllText(path, HtmlWriter.Write(doc))));
        registry.AddRenderer(new Renderer("docx", (doc, path) => File.WriteAllBytes(path, DocxWriter.Write(doc))));

        registry.AddFunction(new PluginFunction("toc", [], _ => Part(new DocContents())));
        registry.AddFunction(new PluginFunction("page_break", [], _ => Part(new DocPageBreak())));
        registry.AddFunction(new PluginFunction("math", ["text", "label?"], args =>
            Part(new DocMath(Text(args, 0, "math", "text"), Label(args, 1, "math")))));
        registry.AddFunction(new PluginFunction("figure", ["value", "caption?", "label?"], args =>
        {
            var blocks = Content.Blocks(args[0]);
            DocBlock body = blocks.Count == 1 ? blocks[0] : new DocQuote(blocks);
            if (body is DocFigure)
            {
                throw new SinewPluginException("this is already a figure");
            }

            string? caption = args.Count > 1 && args[1] is not null ? Text(args, 1, "figure", "caption") : null;
            return Part(new DocFigure(body, caption is null ? null : Markup.Inlines(caption, full: true), Label(args, 2, "figure")));
        }));
        registry.AddFunction(new PluginFunction("raw", ["format", "text"], args =>
        {
            string format = Text(args, 0, "raw", "format");
            if (format is not ("typst" or "html"))
            {
                throw new SinewPluginException($"raw: the format must be \"typst\" or \"html\", not \"{format}\"");
            }

            return Part(new DocRaw(format, Text(args, 1, "raw", "text")));
        }));
        registry.AddPresenter(new PartPresenter());
    }

    private static void TypstFiles(Prepared doc, string path)
    {
        // pictures go next to the markup as report-1.svg, report-2.png …, and the bibliography as references.bib
        string stem = Path.GetFileNameWithoutExtension(path);
        string folder = Path.GetDirectoryName(path) ?? ".";
        var (markup, images) = TypstWriter.Write(doc, n => $"{stem}-{n}");
        foreach (var (name, data) in images)
        {
            File.WriteAllBytes(Path.Combine(folder, name), data);
        }

        if (doc.Options.Bibliography is { } bib && doc.Cites)
        {
            string target = Path.Combine(folder, TypstWriter.BibFile);
            if (!string.Equals(Path.GetFullPath(bib), Path.GetFullPath(target), StringComparison.Ordinal))
            {
                File.Copy(bib, target, overwrite: true);
            }
        }

        File.WriteAllText(path, markup);
    }

    private static SinewObject Part(DocBlock block) => new(Content.PartKind, new SinewDocument("", [block]));

    private static string Text(IReadOnlyList<object?> args, int index, string function, string name)
        => args.Count > index && args[index] is string s ? s : throw new SinewPluginException($"{name}: must be a text");

    private static string? Label(IReadOnlyList<object?> args, int index, string function)
        => args.Count > index && args[index] is not null ? Text(args, index, function, "label") : null;

    private sealed class Renderer(string extension, Action<Prepared, string> write) : IRenderer
    {
        public string Extension => extension;

        public void Render(object? value, string path, IReadOnlyDictionary<string, object?> options)
            => write(Prepared.From(value, options, path), path);
    }

    /// <summary>Shows what the document functions return: in a report as the part itself, elsewhere as text.</summary>
    private sealed class PartPresenter : IPresenter
    {
        public string Kind => Content.PartKind;

        public IReadOnlyList<string> Formats => ["sdm", "terminal", "markdown", "html"];

        public object? Present(SinewObject value, string format, IReadOnlyDictionary<string, object?> options)
        {
            var blocks = Content.Blocks(value);
            return format switch
            {
                "sdm" => blocks,
                "html" => HtmlWriter.Fragment(blocks),
                _ => Content.PlainText(blocks),
            };
        }
    }
}
