using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using BarPos.Sinew.Sdk;
using SinewPlugins.Common;

namespace SinewPlugins.Ods;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "ods";

    public void Register(IPluginRegistry registry)
    {
        var reader = new OdsReader();
        registry.AddReader(reader);
        registry.AddFunction(new PluginFunction("sheets", ["file"], args => OdsReader.SheetNames(Path.GetFullPath(args[0] as string
            ?? throw new SinewPluginException("sheets needs a file name")))));
    }
}

/// <summary>
/// <c>read ods "book.ods" with { sheet: "March", range: "B3:F40", header: true }</c>. Numbers, percentages
/// and currency amounts are exact numbers, dates are dates (or date-times when they have a time), and
/// true/false cells are bools. The first row of the range holds the column names unless header is false.
/// </summary>
public sealed class OdsReader : IReader
{
    private const string Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private const string Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private const string Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    public string Format => "ods";

    public SinewTable Read(string source, IReadOnlyDictionary<string, object?> options)
    {
        Cells.OnlyOptions(options, "ods", "sheet", "range", "header");
        object? sheet = options.GetValueOrDefault("sheet");
        if (sheet is not (null or string or decimal))
        {
            throw new SinewPluginException("sheet must be a sheet name or its number, counting from 1");
        }

        bool header = Cells.Option(options, "header", true, "true or false");
        string? range = Cells.Option<string?>(options, "range", null, "text such as \"B3:F40\"");
        var (name, rows) = ReadSheet(source, sheet);
        rows = Crop(rows, range);
        var columns = new List<List<object?>>();
        int width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        var names = new List<string>();
        for (int c = 0; c < width; c++)
        {
            names.Add(header && rows.Count > 0 && c < rows[0].Count ? Cells.Text(rows[0][c]) : ColumnLetters(c));
            columns.Add([.. rows.Skip(header ? 1 : 0).Select(r => c < r.Count ? r[c] : null)]);
        }

        return Cells.Table(names, columns);
    }

    /// <summary>The names of the sheets in an .ods file, in order.</summary>
    public static List<object?> SheetNames(string path)
    {
        using var zip = Open(path);
        using var xml = Content(zip);
        var names = new List<object?>();
        while (xml.Read())
        {
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "table" && xml.NamespaceURI == Table)
            {
                names.Add(xml.GetAttribute("name", Table) ?? "");
            }
        }

        return names;
    }

    private static ZipArchive Open(string path)
    {
        if (!File.Exists(path))
        {
            throw new SinewPluginException($"file not found: {path}");
        }

        try
        {
            return ZipFile.OpenRead(path);
        }
        catch (InvalidDataException)
        {
            throw new SinewPluginException($"{Path.GetFileName(path)} is not an OpenDocument spreadsheet (.ods); a .fods or .xlsx file needs another reader");
        }
    }

    private static XmlReader Content(ZipArchive zip)
    {
        var entry = zip.GetEntry("content.xml") ?? throw new SinewPluginException("the file has no content.xml, so it is not an .ods spreadsheet");
        return XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = false });
    }

    private static (string Name, List<List<object?>> Rows) ReadSheet(string path, object? wanted)
    {
        using var zip = Open(path);
        using var xml = Content(zip);
        var seen = new List<string>();
        bool skipped = false;
        while (skipped || xml.Read())
        {
            skipped = false;
            if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "table" || xml.NamespaceURI != Table)
            {
                continue;
            }

            string name = xml.GetAttribute("name", Table) ?? "";
            seen.Add(name);
            bool match = wanted switch
            {
                null => true,
                string s => s == name,
                decimal d => d == seen.Count,
                _ => false,
            };
            if (match)
            {
                return (name, Rows(xml));
            }

            xml.Skip(); // leaves the reader on the node after the table, which may be the next table
            skipped = true;
        }

        if (seen.Count == 0)
        {
            throw new SinewPluginException("the spreadsheet has no sheets");
        }

        throw new SinewPluginException(wanted is decimal n
            ? $"there is no sheet {n}; the file has {seen.Count}"
            : $"there is no sheet \"{wanted}\"; sheets: {string.Join(", ", seen.Select(s => $"\"{s}\""))}");
    }

    /// <summary>The rows of the table the reader is on, without the empty rows and columns at the end.</summary>
    private static List<List<object?>> Rows(XmlReader xml)
    {
        var rows = new List<List<object?>>();
        long pendingEmpty = 0; // empty rows are only added when a filled row follows them
        using var table = xml.ReadSubtree();
        table.Read();
        while (table.Read())
        {
            if (table.NodeType != XmlNodeType.Element || table.LocalName != "table-row" || table.NamespaceURI != Table)
            {
                continue;
            }

            int repeat = Repeat(table, "number-rows-repeated");
            var row = Row(table);
            if (row.Count == 0)
            {
                pendingEmpty += repeat;
                continue;
            }

            if (rows.Count + pendingEmpty + repeat > 1_048_576)
            {
                throw new SinewPluginException("the sheet has more than 1,048,576 rows");
            }

            for (long i = 0; i < pendingEmpty; i++)
            {
                rows.Add([]);
            }

            pendingEmpty = 0;
            for (int i = 0; i < repeat; i++)
            {
                rows.Add(i == 0 ? row : [.. row]);
            }
        }

        return rows;
    }

    private static List<object?> Row(XmlReader table)
    {
        var cells = new List<object?>();
        if (table.IsEmptyElement)
        {
            return cells;
        }

        long pendingEmpty = 0;
        using var row = table.ReadSubtree();
        row.Read();
        while (row.Read())
        {
            if (row.NodeType != XmlNodeType.Element || row.NamespaceURI != Table || row.LocalName is not ("table-cell" or "covered-table-cell"))
            {
                continue;
            }

            int repeat = Repeat(row, "number-columns-repeated");
            object? value = row.LocalName == "covered-table-cell" ? null : Cell(row);
            if (value is null)
            {
                pendingEmpty += repeat;
                continue;
            }

            if (cells.Count + pendingEmpty + repeat > 16_384)
            {
                throw new SinewPluginException("a row has more than 16,384 columns");
            }

            for (long i = 0; i < pendingEmpty; i++)
            {
                cells.Add(null);
            }

            pendingEmpty = 0;
            for (int i = 0; i < repeat; i++)
            {
                cells.Add(value);
            }
        }

        return cells;
    }

    private static int Repeat(XmlReader xml, string attribute)
        => int.TryParse(xml.GetAttribute(attribute, Table), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : 1;

    private static object? Cell(XmlReader cell)
    {
        string? type = cell.GetAttribute("value-type", Office);
        string? value = cell.GetAttribute("value", Office);
        object? typed = type switch
        {
            "float" or "percentage" or "currency" => Number(value),
            "date" => Date(cell.GetAttribute("date-value", Office)),
            "time" => cell.GetAttribute("time-value", Office) is { } t ? TimeText(t) : null,
            "boolean" => cell.GetAttribute("boolean-value", Office) is { } b ? b == "true" : null,
            _ => null,
        };
        string text = CellText(cell);
        if (typed is not null)
        {
            return typed;
        }

        return text.Length == 0 ? null : text;
    }

    private static decimal? Number(string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal d))
        {
            return d;
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double f) && Math.Abs(f) < 7.9e28 ? (decimal)f : null;
    }

    private static object? Date(string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (value.Length == 10 && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : value;
    }

    /// <summary>PT14H30M00S → 14:30:00.</summary>
    private static string TimeText(string value)
    {
        try
        {
            return XmlConvert.ToTimeSpan(value).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return value;
        }
    }

    /// <summary>The text of a cell: its paragraphs joined by new lines, with spaces, tabs and line breaks.</summary>
    private static string CellText(XmlReader cell)
    {
        if (cell.IsEmptyElement)
        {
            return "";
        }

        var text = new StringBuilder();
        int paragraphs = 0;
        using var inner = cell.ReadSubtree();
        inner.Read();
        while (inner.Read())
        {
            switch (inner.NodeType)
            {
                case XmlNodeType.Element when inner.NamespaceURI == Text && inner.LocalName is "p" or "h":
                    if (paragraphs++ > 0)
                    {
                        text.Append('\n');
                    }

                    break;
                case XmlNodeType.Element when inner.NamespaceURI == Text && inner.LocalName == "s":
                    text.Append(' ', int.TryParse(inner.GetAttribute("c", Text), out int n) ? n : 1);
                    break;
                case XmlNodeType.Element when inner.NamespaceURI == Text && inner.LocalName == "tab":
                    text.Append('\t');
                    break;
                case XmlNodeType.Element when inner.NamespaceURI == Text && inner.LocalName == "line-break":
                    text.Append('\n');
                    break;
                case XmlNodeType.Element when inner.NamespaceURI == Office && inner.LocalName == "annotation":
                    inner.Skip(); // comments are not the cell's value
                    break;
                case XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace when paragraphs > 0:
                    text.Append(inner.Value);
                    break;
            }
        }

        return text.ToString();
    }

    private static List<List<object?>> Crop(List<List<object?>> rows, string? range)
    {
        if (range is null)
        {
            return rows;
        }

        string[] parts = range.ToUpperInvariant().Split(':');
        if (parts.Length != 2 || Corner(parts[0]) is not var (c1, r1) || Corner(parts[1]) is not var (c2, r2) || c2 < c1 || r2 < r1)
        {
            throw new SinewPluginException($"range \"{range}\" is not a range such as \"B3:F40\"");
        }

        return [.. rows.Skip(r1).Take(r2 - r1 + 1).Select(r => r.Skip(c1).Take(c2 - c1 + 1).ToList())];
    }

    /// <summary>B3 → (1, 2): column and row from 0.</summary>
    private static (int Column, int Row)? Corner(string cell)
    {
        int i = 0;
        int column = 0;
        while (i < cell.Length && char.IsAsciiLetterUpper(cell[i]))
        {
            column = column * 26 + (cell[i] - 'A' + 1);
            i++;
        }

        return i > 0 && i < cell.Length && int.TryParse(cell[i..], NumberStyles.None, CultureInfo.InvariantCulture, out int row) && row > 0
            ? (column - 1, row - 1)
            : null;
    }

    private static string ColumnLetters(int index)
    {
        string letters = "";
        for (int n = index + 1; n > 0; n = (n - 1) / 26)
        {
            letters = (char)('A' + (n - 1) % 26) + letters;
        }

        return letters;
    }
}
