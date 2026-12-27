using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>Writes a document as an EPUB 3 e-book: a chapter for each section, its contents list, maths as MathML and pictures.</summary>
public static partial class EpubWriter
{
    private const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n";

    public static byte[] Write(Prepared doc)
    {
        var o = doc.Options;
        var files = new List<(string Name, string Mime, byte[] Data)>();
        var known = new Dictionary<string, string>(StringComparer.Ordinal); // a picture used twice is one file
        string Save(byte[] data, string mime)
        {
            string hash = Convert.ToHexString(SHA256.HashData(data));
            if (!known.TryGetValue(hash, out string? name))
            {
                name = known[hash] = $"images/image-{known.Count + 1}.{mime switch { SinewPicture.Svg => "svg", "image/jpeg" => "jpg", _ => "png" }}";
                files.Add((name, mime, data));
            }

            return name;
        }

        var chapters = HtmlWriter.Chapters(doc, Save);
        string css = HtmlWriter.Styles(o, f =>
        {
            string name = $"fonts/font-{files.Count + 1}{Path.GetExtension(f.Path).ToLowerInvariant()}";
            files.Add((name, name.EndsWith(".otf", StringComparison.Ordinal) ? "font/otf" : "font/ttf", File.ReadAllBytes(f.Path)));
            return name;
        }) + "\nmain { max-width: none; padding: 0; min-height: 0; } body { background: none; font-size: 1em; }\nsection { break-before: auto; }\n";

        // links between chapters need the name of the chapter's file
        var home = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < chapters.Count; i++)
        {
            foreach (Match id in Ids().Matches(chapters[i].Body))
            {
                home.TryAdd(id.Groups[1].Value, i);
            }
        }

        static string File_(int i) => string.Create(CultureInfo.InvariantCulture, $"chapter-{i + 1}.xhtml");
        string Linked(string body, int at) => Links().Replace(body, m => home.TryGetValue(m.Groups[1].Value, out int i)
            ? i == at ? m.Value : $"href=\"{File_(i)}#{m.Groups[1].Value}\""
            : m.Value);
        string X(string text) => DocxWriter.X(text);

        string title = o.Title ?? o.Subject ?? "Document";
        string uuid = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(title + "\n" + string.Join("\n", chapters.Select(c => c.Body)))).AsSpan(0, 16)).ToString();
        string Page(string name, string body, string attributes = "") => Head + "<!DOCTYPE html>\n<html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:epub=\"http://www.idpf.org/2007/ops\" "
            + $"lang=\"{o.Lang}\" xml:lang=\"{o.Lang}\">\n<head><title>{X(name)}</title><link rel=\"stylesheet\" type=\"text/css\" href=\"style.css\"/></head>\n<body class=\"{o.Template}\"{attributes}>\n{body}\n</body>\n</html>\n";

        var manifest = new StringBuilder();
        var spine = new StringBuilder();
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            // the type goes first and unpacked, so that readers can tell the file by its first bytes
            Zip.Add(zip, "mimetype", Encoding.ASCII.GetBytes("application/epub+zip"), stored: true);
            Zip.Add(zip, "META-INF/container.xml", Head + "<container version=\"1.0\" xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"><rootfiles><rootfile full-path=\"EPUB/package.opf\" media-type=\"application/oebps-package+xml\"/></rootfiles></container>");
            for (int i = 0; i < chapters.Count; i++)
            {
                string body = Linked(chapters[i].Body, i);
                Zip.Add(zip, "EPUB/" + File_(i), Page(chapters[i].Title.Length > 0 ? chapters[i].Title : title, "<main>\n" + body + "</main>"));
                string properties = string.Join(' ', new[] { body.Contains("<math", StringComparison.Ordinal) ? "mathml" : "", body.Contains("<svg", StringComparison.Ordinal) ? "svg" : "", body.Contains("<script", StringComparison.Ordinal) ? "scripted" : "" }.Where(p => p.Length > 0));
                manifest.Append(CultureInfo.InvariantCulture, $"    <item id=\"c{i + 1}\" href=\"{File_(i)}\" media-type=\"application/xhtml+xml\"{(properties.Length > 0 ? $" properties=\"{properties}\"" : "")}/>\n");
                spine.Append(CultureInfo.InvariantCulture, $"    <itemref idref=\"c{i + 1}\"/>\n");
            }

            for (int i = 0; i < files.Count; i++)
            {
                Zip.Add(zip, "EPUB/" + files[i].Name, files[i].Data);
                manifest.Append(CultureInfo.InvariantCulture, $"    <item id=\"f{i + 1}\" href=\"{files[i].Name}\" media-type=\"{files[i].Mime}\"/>\n");
            }

            string nav = Contents(doc, id => home.TryGetValue(id, out int i) ? $"{File_(i)}#{id}" : File_(0));
            if (nav.Length == 0)
            {
                nav = $"<ol><li><a href=\"{File_(0)}\">{X(title)}</a></li></ol>";
            }

            Zip.Add(zip, "EPUB/nav.xhtml", Page(doc.Words.Contents, $"<nav epub:type=\"toc\" class=\"toc\"><h2>{X(doc.Words.Contents)}</h2>\n{nav}</nav>"));
            Zip.Add(zip, "EPUB/style.css", css);
            string modified = (o.Day ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00Z";
            Zip.Add(zip, "EPUB/package.opf", Head + $"<package xmlns=\"http://www.idpf.org/2007/opf\" version=\"3.0\" unique-identifier=\"id\" xml:lang=\"{o.Lang}\">\n"
                + $"  <metadata xmlns:dc=\"http://purl.org/dc/elements/1.1/\">\n    <dc:identifier id=\"id\">urn:uuid:{uuid}</dc:identifier>\n    <dc:title>{X(title)}</dc:title>\n    <dc:language>{o.Lang}</dc:language>\n"
                + string.Concat(o.Authors.Select(a => $"    <dc:creator>{X(a)}</dc:creator>\n"))
                + (o.Day is { } day ? $"    <dc:date>{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}</dc:date>\n" : "")
                + $"    <meta property=\"dcterms:modified\">{modified}</meta>\n  </metadata>\n  <manifest>\n"
                + "    <item id=\"nav\" href=\"nav.xhtml\" media-type=\"application/xhtml+xml\" properties=\"nav\"/>\n    <item id=\"css\" href=\"style.css\" media-type=\"text/css\"/>\n"
                + $"{manifest}  </manifest>\n  <spine>\n{(o.Toc ? "    <itemref idref=\"nav\"/>\n" : "")}{spine}  </spine>\n</package>\n");
        }

        return stream.ToArray();
    }

    /// <summary>The sections as nested lists of links.</summary>
    private static string Contents(Prepared doc, Func<string, string> link)
    {
        string List(IEnumerable<DocBlock> blocks)
        {
            string items = string.Concat(blocks.OfType<DocSection>().Select(s => $"<li><a href=\"{link(doc.Numbers.AnchorOf(s)!)}\">"
                + DocxWriter.X((doc.Options.Numbering ? doc.Numbers.Of(s) + " " : "") + s.Title) + $"</a>{List(s.Blocks)}</li>\n"));
            return items.Length == 0 ? "" : $"<ol>\n{items}</ol>\n";
        }

        return List(doc.Blocks);
    }

    [GeneratedRegex(" id=\"([^\"]+)\"")]
    private static partial Regex Ids();

    [GeneratedRegex("href=\"#([^\"]+)\"")]
    private static partial Regex Links();
}
