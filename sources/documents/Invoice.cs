using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// The invoice template: a table of lines (description, quantity, price and perhaps a tax rate) becomes an invoice
/// with amounts, tax by rate and the total worked out exactly, in decimals. What a report has before and after the
/// table stays where it is.
/// </summary>
public static class Invoice
{
    // the words a column can be called by, in the languages documents know
    private static readonly Dictionary<string, string[]> Names = new()
    {
        ["description"] = ["description", "item", "name", "product", "service", "nazwa", "opis", "towar", "usługa", "usluga", "beschreibung", "artikel", "désignation", "designation", "descripción", "descripcion", "concepto"],
        ["quantity"] = ["quantity", "qty", "count", "hours", "units", "ilość", "ilosc", "menge", "anzahl", "quantité", "quantite", "cantidad"],
        ["price"] = ["price", "unit_price", "rate", "cena", "cena_netto", "preis", "einzelpreis", "prix", "precio"],
        ["tax"] = ["tax", "vat", "tax_rate", "vat_rate", "stawka", "stawka_vat", "mwst", "ust", "tva", "iva"],
        ["amount"] = ["amount", "net", "total", "sum", "kwota", "wartość", "wartosc", "netto", "betrag", "montant", "importe"],
    };

    public static List<DocBlock> Build(SinewDocument document, Options o)
    {
        var words = Words.For(o.Lang);
        var blocks = document.Blocks.ToList();
        int at = blocks.FindIndex(b => Lines(b) is not null);
        if (at < 0)
        {
            throw new SinewPluginException("template: an invoice needs a table with its lines: a description, a quantity and a price, or an amount");
        }

        blocks[at] = Table(Lines(blocks[at])!, o, words);
        blocks.Insert(0, Head(o, words));
        if (o.Payment.Count > 0)
        {
            blocks.Add(new DocParagraph([new DocStrong([new DocText(words.Payment)])]));
            blocks.AddRange(o.Payment.Select(line => new DocParagraph(line)));
        }

        return blocks;
    }

    /// <summary>The top: the invoice's number and dates, then the seller beside the buyer.</summary>
    private static DocSides Head(Options o, Words words)
    {
        static IReadOnlyList<DocSideLine> Dated(string label, string? date) => date is null ? [] : [new(label, "label"), new(date)];
        static IReadOnlyList<DocSideLine> Party(string label, IReadOnlyList<string> lines) => lines.Count == 0 ? [] : [new(label, "label"), .. lines.Select(l => new DocSideLine(l))];

        string title = o.Title is { Length: > 0 } given ? given : words.Invoice;
        return new DocSides([
            ([new DocSideLine(o.Number is null ? title : $"{title} {o.Number}", "title")], [.. Dated(words.Date, o.Date), .. Dated(words.Due, o.Due)]),
            (Party(words.Seller, o.From.Count > 0 ? o.From : o.Authors), Party(words.Buyer, o.To)),
        ]);
    }

    /// <summary>The table's columns by what they mean, when it can be an invoice's lines; a table inside a figure counts too.</summary>
    private static (DocTable Table, Dictionary<string, int> Columns)? Lines(DocBlock block)
    {
        if ((block as DocFigure)?.Body as DocTable is { } inner)
        {
            block = inner;
        }

        if (block is not DocTable table)
        {
            return null;
        }

        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < table.Columns.Count; i++)
        {
            string name = table.Columns[i].Name.ToLowerInvariant().Replace(' ', '_');
            if (Names.FirstOrDefault(n => n.Value.Contains(name)).Key is { } meaning)
            {
                columns.TryAdd(meaning, i);
            }
        }

        // the first text column describes the line when none is called so
        int text = table.Columns.ToList().FindIndex(c => c.Type == "text");
        if (!columns.ContainsKey("description") && text >= 0)
        {
            columns["description"] = text;
        }

        return columns.ContainsKey("description") && (columns.ContainsKey("amount") || columns.ContainsKey("price")) ? (table, columns) : null;
    }

    private static DocTable Table((DocTable Table, Dictionary<string, int> Columns)? lines, Options o, Words words)
    {
        var (table, columns) = lines!.Value;
        int Column(string meaning) => columns.TryGetValue(meaning, out int i) ? i : -1;
        int money = Column("price") >= 0 ? Column("price") : Column("amount");
        string? unit = table.Columns[money].Unit;
        bool taxed = Column("tax") >= 0 || o.Tax is not null;

        string Money(decimal amount) => Grouped(amount, 2) + (unit is null ? "" : " " + unit);
        decimal Value(DocRow row, string meaning, decimal? otherwise, int number)
        {
            object? value = Column(meaning) is >= 0 and var i && i < row.Cells.Count ? row.Cells[i].Value : null;
            return value switch
            {
                decimal d => d,
                double f => (decimal)f,
                SinewQuantity q => q.Value,
                null when otherwise is { } known => known,
                _ => throw new SinewPluginException($"line {number} of the invoice has no {(value is null ? meaning : $"number for its {meaning}")}"),
            };
        }

        var rows = new List<DocRow>();
        var taxes = new SortedDictionary<decimal, decimal>(); // rate → the net amount taxed at it
        decimal net = 0;
        DocCell Cell(string text, decimal? value = null) => new(value, text);
        var body = table.Rows.Where(r => r.Kind == "body").ToList();
        for (int n = 0; n < body.Count; n++)
        {
            var row = body[n];
            var cells = new List<DocCell> { Cell(row.Cells[Column("description")].Text) };
            decimal amount;
            if (Column("price") >= 0)
            {
                decimal quantity = Value(row, "quantity", 1, n + 1), price = Value(row, "price", null, n + 1);
                cells.Add(Cell(Column("quantity") >= 0 ? row.Cells[Column("quantity")].Text : "1", quantity));
                cells.Add(Cell(Money(price), price));
                amount = Column("amount") >= 0 ? Value(row, "amount", null, n + 1) : Math.Round(quantity * price, 2, MidpointRounding.AwayFromZero);
            }
            else
            {
                amount = Value(row, "amount", null, n + 1);
            }

            if (taxed)
            {
                decimal rate = Value(row, "tax", o.Tax ?? 0, n + 1);
                cells.Add(Cell(Percent(rate), rate));
                taxes[rate] = taxes.GetValueOrDefault(rate) + amount;
            }

            cells.Add(Cell(Money(amount), amount));
            net += amount;
            rows.Add(new DocRow(cells));
        }

        List<DocColumn> heads = [new("description", words.Description, "text")];
        if (Column("price") >= 0)
        {
            heads.Add(new DocColumn("quantity", words.Quantity, "number", Align: "right"));
            heads.Add(new DocColumn("price", words.Price, "number", unit, 2, "right"));
        }

        if (taxed)
        {
            heads.Add(new DocColumn("tax", words.Tax, "number", Align: "right"));
        }

        heads.Add(new DocColumn("amount", words.Amount, "number", unit, 2, "right"));

        void Sum(string label, decimal amount, string kind) => rows.Add(new DocRow([new DocCell(null, label, new DocCellStyle(Align: "right"), heads.Count - 1), Cell(Money(amount), amount)], kind));
        decimal total = net;
        if (taxed)
        {
            Sum(words.Net, net, "subtotal");
            foreach (var (rate, taxable) in taxes)
            {
                decimal tax = Math.Round(taxable * rate / 100, 2, MidpointRounding.AwayFromZero);
                total += tax;
                Sum($"{words.Tax} {Percent(rate)}", tax, "body");
            }
        }

        Sum(words.Total, total, "total");
        return new DocTable(heads, rows, Notes: table.Notes);
    }

    private static string Percent(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    /// <summary>1234.5 → 1 234.50, with spaces that do not break.</summary>
    private static string Grouped(decimal value, int places)
    {
        string text = Math.Abs(value).ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        int point = text.IndexOf('.', StringComparison.Ordinal);
        for (int i = (point < 0 ? text.Length : point) - 3; i > 0; i -= 3)
        {
            text = text.Insert(i, "\u00A0");
        }

        return (value < 0 ? "−" : "") + text;
    }
}
