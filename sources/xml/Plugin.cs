using System.Xml;
using System.Xml.Linq;
using BarPos.Sinew.Sdk;
using SinewPlugins.Common;

namespace SinewPlugins.Xml;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "xml";

    public void Register(IPluginRegistry registry) => registry.AddReader(new XmlTableReader());
}

/// <summary>
/// <c>read xml "orders.xml" with { rows: "order" }</c>: each <c>order</c> element is a row. Its attributes and
/// child elements are the columns; a child with children of its own adds columns named parent_child, and a
/// child that repeats is joined with ", ". Without rows, the rows are the element that repeats most under the
/// document's root. Column types are guessed from the text, as for CSV.
/// </summary>
public sealed class XmlTableReader : IReader
{
    public string Format => "xml";

    public SinewTable Read(string source, IReadOnlyDictionary<string, object?> options)
    {
        Cells.OnlyOptions(options, "xml", "rows");
        string? rowsPath = Cells.Option<string?>(options, "rows", null, "an element name such as \"order\", or a path such as \"orders/order\"");
        if (!File.Exists(source))
        {
            throw new SinewPluginException($"file not found: {source}");
        }

        XDocument document;
        try
        {
            using var stream = File.OpenRead(source);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new SinewPluginException($"{Path.GetFileName(source)} is not well-formed XML: {ex.Message}");
        }

        var root = document.Root ?? throw new SinewPluginException("the document is empty");
        var rows = rowsPath is null ? Repeated(root) : Find(root, rowsPath);
        var names = new List<string>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var records = new List<Dictionary<string, string>>();
        foreach (var row in rows)
        {
            var record = new Dictionary<string, string>(StringComparer.Ordinal);
            Flatten(row, "", record, top: true);
            foreach (string key in record.Keys)
            {
                if (index.TryAdd(key, names.Count))
                {
                    names.Add(key);
                }
            }

            records.Add(record);
        }

        var columns = names.Select(name =>
        {
            var texts = records.Select(r => r.TryGetValue(name, out string? text) ? text : null).ToList();
            return (IReadOnlyList<object?>)Cells.Guess(texts).Values;
        }).ToList();
        return Cells.Table(names, columns);
    }

    /// <summary>The element that repeats most under one parent, anywhere in the document; the shallower one on a tie.</summary>
    private static List<XElement> Repeated(XElement root)
    {
        var best = root.DescendantsAndSelf()
            .SelectMany(parent => parent.Elements().GroupBy(e => e.Name).Select(g => (Parent: parent, Group: g.ToList())))
            .OrderByDescending(c => c.Group.Count)
            .ThenBy(c => c.Parent.AncestorsAndSelf().Count())
            .FirstOrDefault();
        return best.Group is { Count: > 0 } rows
            ? rows
            : throw new SinewPluginException($"<{root.Name.LocalName}> has no child elements to read as rows");
    }

    /// <summary>Elements named <paramref name="path"/> anywhere (order), or by path from the root (orders/order).</summary>
    private static List<XElement> Find(XElement root, string path)
    {
        string[] steps = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (steps.Length == 0)
        {
            throw new SinewPluginException("rows must name an element, such as \"order\"");
        }

        IEnumerable<XElement> found;
        if (steps.Length == 1)
        {
            found = root.DescendantsAndSelf().Where(e => e.Name.LocalName == steps[0]);
        }
        else
        {
            found = steps[0] == root.Name.LocalName ? [root] : root.Elements().Where(e => e.Name.LocalName == steps[0]);
            foreach (string step in steps.Skip(1))
            {
                found = found.SelectMany(e => e.Elements()).Where(e => e.Name.LocalName == step);
            }
        }

        var list = found.ToList();
        if (list.Count == 0)
        {
            var known = root.DescendantsAndSelf().Select(e => e.Name.LocalName).Distinct().Take(12);
            throw new SinewPluginException($"no <{steps[^1]}> elements found; elements in the file: {string.Join(", ", known)}");
        }

        return list;
    }

    private static void Flatten(XElement element, string prefix, Dictionary<string, string> record, bool top)
    {
        foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration))
        {
            Add(record, prefix + attribute.Name.LocalName, attribute.Value);
        }

        if (!element.HasElements)
        {
            if (top || element.Value.Length > 0 || !element.HasAttributes)
            {
                string text = element.Value.Trim();
                if (top)
                {
                    if (text.Length > 0)
                    {
                        Add(record, "value", text);
                    }
                }
                else
                {
                    Add(record, prefix.TrimEnd('_'), text);
                }
            }

            return;
        }

        foreach (var child in element.Elements())
        {
            string name = prefix + child.Name.LocalName;
            if (child.HasElements || child.HasAttributes)
            {
                Flatten(child, name + "_", record, top: false);
            }
            else
            {
                Add(record, name, child.Value.Trim());
            }
        }
    }

    private static void Add(Dictionary<string, string> record, string key, string value)
        => record[key] = record.TryGetValue(key, out string? existing) ? existing + ", " + value : value;
}
