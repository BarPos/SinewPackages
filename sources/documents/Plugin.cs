using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Typesets reports and other values as documents: <c>report | save "out/report.pdf" with { template: "article" }</c>.
/// PDF goes through the bundled Typst; the other formats are written here.
/// </summary>
public sealed class Plugin : ISinewPlugin
{
    /// <summary>The kinds of file, by extension, and what writes them.</summary>
    private static readonly Dictionary<string, Action<Prepared, string>> Writers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pdf"] = Typst.Pdf,
        ["docx"] = (doc, path) => File.WriteAllBytes(path, DocxWriter.Write(doc)),
        ["doc"] = (doc, path) => File.WriteAllBytes(path, DocWriter.Write(doc)),
        ["rtf"] = (doc, path) => File.WriteAllBytes(path, RtfWriter.Write(doc)),
        ["odt"] = (doc, path) => File.WriteAllBytes(path, OdtWriter.Write(doc)),
        ["html"] = (doc, path) => File.WriteAllText(path, HtmlWriter.Write(doc)),
        ["epub"] = (doc, path) => File.WriteAllBytes(path, EpubWriter.Write(doc)),
        ["tex"] = LatexFiles,
        ["typ"] = TypstFiles,
    };

    public string Name => "documents";

    public void Register(IPluginRegistry registry)
    {
        foreach (var (extension, write) in Writers)
        {
            registry.AddRenderer(new Renderer(extension, write));
        }

        registry.AddFunction(new PluginFunction("toc", [], _ => Part(new DocContents())));
        foreach (string kind in new[] { DocListOf.Figures, DocListOf.Tables, DocListOf.Listings })
        {
            registry.AddFunction(new PluginFunction("list_of_" + kind, [], _ => Part(OwnParts.ListOf(kind))));
        }

        registry.AddFunction(new PluginFunction("appendix", [], _ => Part(OwnParts.Appendix())));
        registry.AddFunction(new PluginFunction("bibliography", ["files?"], args => Part(OwnParts.Bibliography(args.Count == 0 ? [] : args[0] switch
        {
            null => [],
            string file => [file],
            IEnumerable<object?> list => [.. list.Select(f => f as string ?? throw new SinewPluginException("files: must be a text or a list of texts"))],
            _ => throw new SinewPluginException("files: must be a text or a list of texts"),
        }))));
        registry.AddFunction(new PluginFunction("code", ["text", "language?", "caption?", "label?"], args =>
        {
            string? Optional(int i, string name) => args.Count > i && args[i] is not null ? Text(args, i, "code", name) : null;
            var code = new DocCode(Optional(1, "language") ?? "text", Text(args, 0, "code", "text").Trim('\r', '\n'));
            string? caption = Optional(2, "caption"), label = Label(args, 3, "code");
            return Part(caption is null && label is null ? code : new DocFigure(code, caption is null ? null : Markup.Inlines(caption, full: true), label));
        }));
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
            if (format is not ("typst" or "html" or "latex"))
            {
                throw new SinewPluginException($"raw: the format must be \"typst\", \"html\" or \"latex\", not \"{format}\"");
            }

            return Part(new DocRaw(format, Text(args, 1, "raw", "text")));
        }));
        registry.AddFunction(new PluginFunction("merge", ["template", "rows", "name", "by?", "options?"], args =>
        {
            var options = args.Count > 4 && args[4] is not null ? args[4] as IReadOnlyDictionary<string, object?> ?? throw new SinewPluginException("options: must be a record, as after save … with") : new Dictionary<string, object?>();
            return Merge.Run(Text(args, 0, "merge", "template"), args.Count > 1 ? args[1] : null, Text(args, 2, "merge", "name"), args.Count > 3 && args[3] is not null ? Text(args, 3, "merge", "by") : null, options, Save);
        }));
        // the same as writing @label and [@key] in the text, for labels and keys kept in variables
        registry.AddFunction(new PluginFunction("ref", ["label"], args => "@" + Text(args, 0, "ref", "label").TrimStart('@')));
        registry.AddFunction(new PluginFunction("cite", ["key"], args => $"[@{Text(args, 0, "cite", "key").TrimStart('@')}]"));
        registry.AddPresenter(new PartPresenter());
    }

    /// <summary>The markup, with its pictures (report-1.svg, …), bibliography and styles next to it.</summary>
    private static void TypstFiles(Prepared doc, string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        string? template = doc.Options.TemplateFiles.TryGetValue(".typ", out string? file)
            ? Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(path))!, file).Replace('\\', '/') : null;
        var (markup, files) = TypstWriter.Write(doc, n => $"{stem}-{n}", template);
        Save(path, markup, files);
    }

    private static void LatexFiles(Prepared doc, string path)
    {
        var (text, files) = LatexWriter.Write(doc, Path.GetFileNameWithoutExtension(path));
        Save(path, text, files);
    }

    private static void Save(string path, string text, IEnumerable<(string Name, byte[] Data)> files)
    {
        string folder = Path.GetDirectoryName(path) ?? ".";
        foreach (var (name, data) in files)
        {
            string target = Path.Combine(folder, name);

            // the document may stand next to its bibliography, which then stays as it is
            if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(data))
            {
                File.WriteAllBytes(target, data);
            }
        }

        File.WriteAllText(path, text);
    }

    /// <summary>Writes a value as the kind of document its path names.</summary>
    private static void Save(object? value, string path, IReadOnlyDictionary<string, object?> options)
    {
        string extension = Path.GetExtension(path).TrimStart('.');
        if (!Writers.TryGetValue(extension, out var write))
        {
            throw new SinewPluginException($"name: documents are {string.Join(", ", Writers.Keys.Select(k => "." + k))} files, not \".{extension}\"");
        }

        write(Prepared.From(value, options, path), path);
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
