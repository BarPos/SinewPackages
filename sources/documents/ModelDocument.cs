using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// A Word document used as a model, as in Pandoc: a new document takes its styles (fonts, colours, headings), its
/// page size and margins, and its headers and footers. Its text is not used.
/// </summary>
public sealed partial class ModelDocument
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    private readonly XElement styles;
    private readonly Dictionary<string, string> renamed = new(StringComparer.Ordinal); // this plugin's style → the model's

    private ModelDocument(XElement styles) => this.styles = styles;

    /// <summary>The page settings of the model's last section, naming the header and footer parts in <see cref="Relations"/>.</summary>
    public string? Section { get; private set; }

    /// <summary>The model's files the new document needs: theme, fonts, headers, footers and their pictures.</summary>
    public List<(string Name, byte[] Data)> Parts { get; } = [];

    public List<(string Id, string Type, string Target, bool External)> Relations { get; } = [];

    /// <summary>The content types of <see cref="Parts"/>: by file extension, or by part name when it starts with a slash.</summary>
    public List<(string Name, string Type)> ContentTypes { get; } = [];

    public static ModelDocument Read(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            byte[]? Bytes(string name)
            {
                if (zip.GetEntry(name) is not { } entry)
                {
                    return null;
                }

                using var s = entry.Open();
                using var copy = new MemoryStream();
                s.CopyTo(copy);
                return copy.ToArray();
            }

            XElement? Part(string name) => Bytes(name) is { } data ? XElement.Load(new MemoryStream(data)) : null;
            var result = new ModelDocument(Part("word/styles.xml") ?? throw new InvalidDataException("no styles"));
            var types = Part("[Content_Types].xml") ?? throw new InvalidDataException("no content types");
            var relations = Part("word/_rels/document.xml.rels")?.Elements(Rel + "Relationship").ToList() ?? [];

            void Take(string name)
            {
                if (Bytes(name) is not { } data || result.Parts.Any(p => p.Name == name))
                {
                    return;
                }

                result.Parts.Add((name, data));
                if (types.Elements(Ct + "Override").FirstOrDefault(t => (string?)t.Attribute("PartName") == "/" + name) is { } type)
                {
                    result.ContentTypes.Add(("/" + name, (string)type.Attribute("ContentType")!));
                }
                else if (types.Elements(Ct + "Default").FirstOrDefault(t => name.EndsWith("." + (string?)t.Attribute("Extension"), StringComparison.OrdinalIgnoreCase)) is { } byExtension)
                {
                    result.ContentTypes.Add((((string)byExtension.Attribute("Extension")!).ToLowerInvariant(), (string)byExtension.Attribute("ContentType")!));
                }
            }

            foreach (var relation in relations)
            {
                string type = (string?)relation.Attribute("Type") ?? "", target = (string?)relation.Attribute("Target") ?? "";
                string kind = type[(type.LastIndexOf('/') + 1)..];
                if (kind is not ("theme" or "fontTable" or "header" or "footer"))
                {
                    continue;
                }

                string id = "model-" + (string?)relation.Attribute("Id");
                string part = target.StartsWith('/') ? target[1..] : "word/" + target;
                Take(part);
                if (result.Parts.All(p => p.Name != part))
                {
                    continue;
                }

                result.Relations.Add((id, type, "/" + part, false));

                // a header's pictures come along, under names of their own so they do not meet the document's
                string rels = $"word/_rels/{Path.GetFileName(part)}.rels";
                if (kind != "theme" && Part(rels) is { } inner)
                {
                    foreach (var picture in inner.Elements(Rel + "Relationship").Where(p => (string?)p.Attribute("TargetMode") != "External"))
                    {
                        string from = "word/" + (string?)picture.Attribute("Target");
                        Take(from);
                        int at = result.Parts.FindIndex(p => p.Name == from);
                        if (at >= 0 && !Path.GetFileName(from).StartsWith("model-", StringComparison.Ordinal))
                        {
                            result.Parts[at] = ("word/" + Path.GetDirectoryName((string)picture.Attribute("Target")!)!.Replace('\\', '/') + "/model-" + Path.GetFileName(from), result.Parts[at].Data);
                        }

                        string folder = Path.GetDirectoryName((string)picture.Attribute("Target")!)!.Replace('\\', '/');
                        picture.SetAttributeValue("Target", $"{folder}/model-{Path.GetFileName(from)}");
                    }

                    result.Parts.Add((rels, Encoding.UTF8.GetBytes(inner.ToString(SaveOptions.DisableFormatting))));
                }
            }

            if (Part("word/document.xml")?.Element(W + "body")?.Element(W + "sectPr") is { } section)
            {
                var copy = new XElement(section);
                copy.Attributes().Remove();
                foreach (var link in copy.Elements().Where(e => e.Name == W + "headerReference" || e.Name == W + "footerReference").ToList())
                {
                    string id = "model-" + (string?)link.Attribute(R + "id");
                    if (result.Relations.Any(r => r.Id == id))
                    {
                        link.SetAttributeValue(R + "id", id);
                    }
                    else
                    {
                        link.Remove();
                    }
                }

                result.Section = string.Concat(copy.Elements().Select(e => Declarations().Replace(e.ToString(SaveOptions.DisableFormatting), "")));
            }

            return result;
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
        {
            throw new SinewPluginException($"{Path.GetFileName(file)} is not a Word .docx file this plugin can read ({ex.Message})");
        }
    }

    // the document declares the same prefixes at its start
    [GeneratedRegex(" xmlns:(w|r)=\"[^\"]*\"")]
    private static partial Regex Declarations();

    [GeneratedRegex("<w:(pStyle|rStyle|tblStyle) w:val=\"([^\"]*)\"/>")]
    private static partial Regex StyleNames();

    /// <summary>
    /// The model's styles, with those of <paramref name="own"/> it lacks added. Styles are matched by name, because
    /// Word gives them other identifiers in other languages.
    /// </summary>
    public string Merge(string own)
    {
        static string Name(XElement style) => ((string?)style.Element(W + "name")?.Attribute(W + "val") ?? "").ToLowerInvariant();
        static string Id(XElement style) => (string?)style.Attribute(W + "styleId") ?? "";

        var merged = new XElement(styles);
        var byName = merged.Elements(W + "style").GroupBy(Name).ToDictionary(g => g.Key, g => Id(g.First()), StringComparer.Ordinal);
        var ids = merged.Elements(W + "style").Select(Id).ToHashSet(StringComparer.Ordinal);
        var added = new List<XElement>();
        foreach (var style in XElement.Parse(own).Elements(W + "style"))
        {
            string id = Id(style);
            if (byName.TryGetValue(Name(style), out string? theirs))
            {
                renamed[id] = theirs;
                continue;
            }

            string free = id;
            while (!ids.Add(free))
            {
                free += "Sinew";
            }

            renamed[id] = free;
            var copy = new XElement(style);
            copy.SetAttributeValue(W + "styleId", free);
            added.Add(copy);
        }

        foreach (var link in added.Elements().Where(e => e.Name == W + "basedOn" || e.Name == W + "next"))
        {
            link.SetAttributeValue(W + "val", renamed.GetValueOrDefault((string)link.Attribute(W + "val")!, (string)link.Attribute(W + "val")!));
        }

        merged.Add(added);
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" + merged.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>A part of the document with the model's names for its styles.</summary>
    public string Renamed(string part) => StyleNames().Replace(part, m => $"<w:{m.Groups[1].Value} w:val=\"{renamed.GetValueOrDefault(m.Groups[2].Value, m.Groups[2].Value)}\"/>");
}
