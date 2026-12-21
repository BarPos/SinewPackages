using System.Globalization;
using System.Net;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Tables;

/// <summary>Shows a styled table in the terminal, as HTML or Markdown, and gives documents a rich table.</summary>
public sealed class StyledPresenter : IPresenter
{
    public string Kind => Styled.Kind;

    public IReadOnlyList<string> Formats => ["terminal", "html", "markdown", "sdm"];

    public object? Present(SinewObject value, string format, IReadOnlyDictionary<string, object?> options)
    {
        var styled = Styled.From(value, "show");
        var table = Layout.Build(styled);
        return format switch
        {
            "terminal" => Terminal.Write(table, styled, Colors(options), Width(options)),
            "html" => HtmlTable.Write(table, styled, options.GetValueOrDefault("interactive") is true),
            "markdown" => MarkdownTable.Write(table),
            "sdm" => table,
            _ => throw new SinewPluginException($"a styled table cannot be shown as {format}"),
        };
    }

    /// <summary>Colours when Sinew says the terminal has them; plain text when it does not say, or NO_COLOR is set.</summary>
    private static bool Colors(IReadOnlyDictionary<string, object?> options)
        => options.GetValueOrDefault("color") is true && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

    private static int? Width(IReadOnlyDictionary<string, object?> options)
        => options.GetValueOrDefault("width") is decimal w && w >= 20 ? (int)w : null;
}

/// <summary>A table with rules above and below the header and the body, as typeset tables have.</summary>
internal static class Terminal
{
    private const int BarWidth = 10;

    public static string Write(DocTable table, Styled styled, bool colors, int? maxWidth)
    {
        int n = table.Columns.Count;
        var sb = new StringBuilder();
        if (table.Title is { } title)
        {
            sb.Append(colors ? $"\u001b[1m{title}\u001b[0m" : title).Append('\n');
        }

        if (table.Subtitle is { } subtitle)
        {
            sb.Append(colors ? $"\u001b[2m{subtitle}\u001b[0m" : subtitle).Append('\n');
        }

        if (n == 0)
        {
            return sb.Append("(no columns)").ToString();
        }

        // the text of every cell, wrapped to its column's width
        var widths = new int[n];
        for (int c = 0; c < n; c++)
        {
            var column = table.Columns[c];
            int natural = Math.Max(Length(column.Label), table.Rows.Where(r => r.Kind != "group" && c < r.Cells.Count).Select(r => Length(CellText(r.Cells[c]))).DefaultIfEmpty(0).Max());
            if (styled.Widths.TryGetValue(column.Name, out int fixedWidth))
            {
                natural = fixedWidth;
            }
            else if (styled.Wraps.Contains(column.Name))
            {
                natural = Math.Min(natural, 30);
            }

            widths[c] = Math.Max(natural, 1);
        }

        // spanners need room over their columns
        foreach (var spanner in table.Spanners ?? [])
        {
            int covered = Enumerable.Range(spanner.First, spanner.Last - spanner.First + 1).Sum(c => widths[c]) + (2 * (spanner.Last - spanner.First));
            if (Length(spanner.Label) > covered)
            {
                widths[spanner.Last] += Length(spanner.Label) - covered;
            }
        }

        int total = widths.Sum() + (2 * (n - 1));
        if (maxWidth is int max && total > max)
        {
            // narrow the widest text columns until the table fits
            for (int guard = 0; guard < 1000 && total > max; guard++)
            {
                int widest = Enumerable.Range(0, n).Where(c => table.Columns[c].Type == "text" && widths[c] > 8).OrderByDescending(c => widths[c]).FirstOrDefault(-1);
                if (widest < 0)
                {
                    break;
                }

                widths[widest]--;
                total--;
            }
        }

        string rule = new('─', total);
        sb.Append(rule).Append('\n');
        if (table.Spanners is { Count: > 0 } spanners)
        {
            var line = new StringBuilder();
            var under = new StringBuilder();
            int at = 0;
            foreach (var spanner in spanners.OrderBy(sp => sp.First))
            {
                int start = Enumerable.Range(0, spanner.First).Sum(c => widths[c] + 2);
                int width = Enumerable.Range(spanner.First, spanner.Last - spanner.First + 1).Sum(c => widths[c]) + (2 * (spanner.Last - spanner.First));
                if (start < at)
                {
                    continue;
                }

                line.Append(' ', start - at).Append(Center(spanner.Label, width));
                under.Append(' ', start - at).Append('─', width);
                at = start + width;
            }

            sb.Append(line.ToString().TrimEnd()).Append('\n').Append(under).Append('\n');
        }

        string Header()
        {
            var h = new StringBuilder();
            for (int c = 0; c < n; c++)
            {
                h.Append(Pad(table.Columns[c].Label, widths[c], table.Columns[c].Align == "left" ? "left" : table.Columns[c].Align));
                if (c < n - 1)
                {
                    h.Append("  ");
                }
            }

            return colors ? $"\u001b[1m{h.ToString().TrimEnd()}\u001b[0m" : h.ToString().TrimEnd();
        }

        sb.Append(Header()).Append('\n').Append(rule).Append('\n');
        int body = 0;
        bool ruled = false;
        foreach (var row in table.Rows)
        {
            if (styled.PageRows is int page && row.Kind == "body" && body > 0 && body % page == 0)
            {
                sb.Append(rule).Append('\n').Append(Header()).Append('\n').Append(rule).Append('\n');
            }

            if (row.Kind == "total" && !ruled)
            {
                sb.Append(rule).Append('\n');
                ruled = true;
            }

            if (row.Kind == "group")
            {
                string text = row.Cells.Count > 0 ? row.Cells[0].Text : "";
                sb.Append(colors ? $"\u001b[1m{text}\u001b[0m" : text).Append('\n');
                continue;
            }

            if (row.Kind == "body")
            {
                body++;
            }

            // a cell may wrap onto several lines
            var lines = new List<string>[n];
            for (int c = 0; c < n; c++)
            {
                string text = c < row.Cells.Count ? CellText(row.Cells[c]) : "";
                lines[c] = Wrap(text, widths[c]);
            }

            int height = lines.Max(l => l.Count);
            for (int y = 0; y < height; y++)
            {
                var line = new StringBuilder();
                for (int c = 0; c < n; c++)
                {
                    var cell = c < row.Cells.Count ? row.Cells[c] : null;
                    string text = y < lines[c].Count ? lines[c][y] : "";
                    string padded = Pad(text, widths[c], cell?.Style?.Align ?? table.Columns[c].Align);
                    line.Append(colors && cell?.Style is { } style ? Paint(padded, style) : padded);
                    if (c < n - 1)
                    {
                        line.Append("  ");
                    }
                }

                sb.Append(line.ToString().TrimEnd()).Append('\n');
            }
        }

        sb.Append(rule);
        foreach (string note in table.Notes ?? [])
        {
            sb.Append('\n').Append(note);
        }

        if (table.Source is { } source)
        {
            sb.Append('\n').Append(colors ? $"\u001b[2mSource: {source}\u001b[0m" : $"Source: {source}");
        }

        return sb.ToString();
    }

    /// <summary>The cell's text, with its bar after it.</summary>
    private static string CellText(DocCell cell)
    {
        if (cell.Style?.Bar is not double share)
        {
            return cell.Text;
        }

        int eighths = (int)Math.Round(Math.Clamp(share, 0, 1) * BarWidth * 8);
        string bar = new string('█', eighths / 8) + (eighths % 8 == 0 ? "" : ((char)('█' + (8 - (eighths % 8)))).ToString());
        return cell.Text + " " + bar.PadRight(BarWidth);
    }

    private static string Paint(string text, DocCellStyle style)
    {
        var codes = new List<string>();
        if (style.Bold)
        {
            codes.Add("1");
        }

        if (style.Color is { } fg)
        {
            var (r, g, b) = Palette.Rgb(fg);
            codes.Add($"38;2;{r};{g};{b}");
        }

        if (style.Background is { } bg)
        {
            var (r, g, b) = Palette.Rgb(bg);
            codes.Add($"48;2;{r};{g};{b}");
        }

        return codes.Count == 0 ? text : $"\u001b[{string.Join(';', codes)}m{text}\u001b[0m";
    }

    private static List<string> Wrap(string text, int width)
    {
        if (Length(text) <= width)
        {
            return [text];
        }

        var lines = new List<string>();
        var line = new StringBuilder();
        foreach (string word in text.Split(' '))
        {
            string rest = word;
            while (Length(rest) > width)
            {
                if (line.Length > 0)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }

                lines.Add(rest[..width]);
                rest = rest[width..];
            }

            if (line.Length > 0 && Length(line.ToString()) + 1 + Length(rest) > width)
            {
                lines.Add(line.ToString());
                line.Clear();
            }

            if (line.Length > 0)
            {
                line.Append(' ');
            }

            line.Append(rest);
        }

        if (line.Length > 0)
        {
            lines.Add(line.ToString());
        }

        return lines;
    }

    private static string Pad(string text, int width, string align)
    {
        int gap = Math.Max(0, width - Length(text));
        return align switch
        {
            "right" => new string(' ', gap) + text,
            "center" => new string(' ', gap / 2) + text + new string(' ', gap - (gap / 2)),
            _ => text + new string(' ', gap),
        };
    }

    private static string Center(string text, int width) => Pad(text, width, "center");

    /// <summary>The width in the terminal: one per character, counting surrogate pairs once.</summary>
    private static int Length(string text) => new StringInfo(text).LengthInTextElements;
}

/// <summary>A self-contained HTML table with its own small style sheet.</summary>
internal static class HtmlTable
{
    private const string Style = """
        <style>
        .sinew-table { border-collapse: collapse; font: 14px/1.4 system-ui, -apple-system, "Segoe UI", sans-serif; color: #191919; margin: 1em 0; }
        .sinew-table caption { text-align: left; padding-bottom: .5em; }
        .sinew-table caption .title { font-size: 1.15em; font-weight: 600; display: block; }
        .sinew-table caption .subtitle { color: #666; display: block; }
        .sinew-table th, .sinew-table td { padding: .3em .75em; vertical-align: top; border: 0; text-align: left; background: transparent; }
        .sinew-table thead { border-top: 2px solid #191919; border-bottom: 1px solid #191919; }
        .sinew-table thead th { font-weight: 600; }
        .sinew-table th.spanner { font-weight: 500; border-bottom: 1px solid #c2c2c2; text-align: center; }
        .sinew-table tbody { border-bottom: 2px solid #191919; }
        .sinew-table tr.group td { font-weight: 600; padding-top: .8em; border-bottom: 1px solid #e7e7e7; }
        .sinew-table tr.subtotal td { border-top: 1px solid #e7e7e7; }
        .sinew-table tr.total td { border-top: 1px solid #191919; }
        .sinew-table tfoot td { color: #666; font-size: .9em; padding-top: .4em; }
        .sinew-table .num { font-variant-numeric: tabular-nums; }
        .sinew-table .track { display: inline-block; width: 6em; margin-left: .5em; text-align: left; }
        .sinew-table .bar { display: inline-block; height: .7em; vertical-align: baseline; }
        .sinew-table tr.subtotal td, .sinew-table tr.total td { font-weight: 600; }
        .sinew-table-tools { font: 13px system-ui, sans-serif; margin: .5em 0; display: flex; gap: .75em; align-items: center; }
        .sinew-table-tools input { padding: .2em .4em; }
        .sinew-table th.sortable { cursor: pointer; user-select: none; }
        .sinew-table th.sortable::after { content: " \2195"; color: #a3a3a3; }
        </style>
        """;

    /// <summary>Sorting, filtering, search and paging; only included when the page asks for it.</summary>
    private const string Script = """
        <script>
        (function () {
          for (const table of document.querySelectorAll("table.sinew-table[data-interactive]")) {
            const body = table.tBodies[0];
            const rows = Array.from(body.rows).filter(r => r.classList.contains("body"));
            const others = Array.from(body.rows).filter(r => !r.classList.contains("body"));
            const size = parseInt(table.dataset.page || "0", 10);
            let page = 0, shown = rows;
            const tools = document.createElement("div");
            tools.className = "sinew-table-tools";
            tools.innerHTML = '<input type="search" placeholder="Search">' + (size ? '<button>&lsaquo;</button><span></span><button>&rsaquo;</button>' : '');
            table.before(tools);
            const search = tools.querySelector("input");
            const label = tools.querySelector("span");
            const buttons = tools.querySelectorAll("button");
            function draw() {
              const pages = size ? Math.max(1, Math.ceil(shown.length / size)) : 1;
              page = Math.min(page, pages - 1);
              rows.forEach(r => r.style.display = "none");
              shown.forEach((r, i) => { r.style.display = !size || Math.floor(i / size) === page ? "" : "none"; body.appendChild(r); });
              others.forEach(r => { r.style.display = shown.length === rows.length ? "" : "none"; body.appendChild(r); });
              if (label) label.textContent = "Page " + (page + 1) + " of " + pages;
            }
            search.addEventListener("input", () => {
              const q = search.value.toLowerCase();
              shown = rows.filter(r => r.textContent.toLowerCase().includes(q));
              page = 0; draw();
            });
            if (buttons.length) {
              buttons[0].addEventListener("click", () => { page = Math.max(0, page - 1); draw(); });
              buttons[1].addEventListener("click", () => { page++; draw(); });
            }
            const heads = table.tHead.rows[table.tHead.rows.length - 1].cells;
            Array.from(heads).forEach((th, c) => {
              th.classList.add("sortable");
              let up = true;
              th.addEventListener("click", () => {
                const key = r => { const cell = r.cells[c]; const v = cell && cell.dataset.value; return v !== undefined && v !== "" && !isNaN(v) ? parseFloat(v) : (cell ? cell.textContent : ""); };
                shown = shown.slice().sort((a, b) => { const x = key(a), y = key(b); return (x < y ? -1 : x > y ? 1 : 0) * (up ? 1 : -1); });
                up = !up; draw();
              });
            });
            draw();
          }
        })();
        </script>
        """;

    public static string Write(DocTable table, Styled styled, bool interactive)
    {
        var sb = new StringBuilder();
        sb.Append(Style).Append('\n');
        sb.Append("<table class=\"sinew-table\"");
        if (interactive)
        {
            sb.Append(" data-interactive");
            if (styled.PageRows is int page)
            {
                sb.Append(CultureInfo.InvariantCulture, $" data-page=\"{page}\"");
            }
        }

        sb.Append(">\n");
        if (table.Title is not null || table.Subtitle is not null)
        {
            sb.Append("<caption>");
            if (table.Title is { } title)
            {
                sb.Append("<span class=\"title\">").Append(Esc(title)).Append("</span>");
            }

            if (table.Subtitle is { } subtitle)
            {
                sb.Append("<span class=\"subtitle\">").Append(Esc(subtitle)).Append("</span>");
            }

            sb.Append("</caption>\n");
        }

        int n = table.Columns.Count;
        sb.Append("<thead>\n");
        if (table.Spanners is { Count: > 0 } spanners)
        {
            sb.Append("<tr>");
            int at = 0;
            foreach (var spanner in spanners.OrderBy(s => s.First))
            {
                if (spanner.First < at)
                {
                    continue;
                }

                for (; at < spanner.First; at++)
                {
                    sb.Append("<th></th>");
                }

                int span = spanner.Last - spanner.First + 1;
                sb.Append(CultureInfo.InvariantCulture, $"<th class=\"spanner\" colspan=\"{span}\">").Append(Esc(spanner.Label)).Append("</th>");
                at += span;
            }

            for (; at < n; at++)
            {
                sb.Append("<th></th>");
            }

            sb.Append("</tr>\n");
        }

        sb.Append("<tr>");
        foreach (var column in table.Columns)
        {
            sb.Append("<th style=\"text-align:").Append(column.Align);
            if (styled.Widths.TryGetValue(column.Name, out int width))
            {
                sb.Append(CultureInfo.InvariantCulture, $";width:{width}ch");
            }

            sb.Append("\">").Append(Esc(column.Label)).Append("</th>");
        }

        sb.Append("</tr>\n</thead>\n<tbody>\n");
        foreach (var row in table.Rows)
        {
            sb.Append("<tr class=\"").Append(row.Kind).Append("\">");
            for (int c = 0; c < row.Cells.Count; c++)
            {
                var cell = row.Cells[c];
                var column = c < n ? table.Columns[c] : null;
                var css = new List<string>();
                string align = cell.Style?.Align ?? (row.Kind == "group" ? "left" : column?.Align ?? "left");
                if (align != "left")
                {
                    css.Add("text-align:" + align);
                }

                if (cell.Style?.Background is { } bg)
                {
                    css.Add("background:" + bg);
                }

                if (cell.Style?.Color is { } fg)
                {
                    css.Add("color:" + fg);
                }

                if (cell.Style is { Bold: true } && row.Kind is "body")
                {
                    css.Add("font-weight:600");
                }

                if (column is not null && styled.Widths.TryGetValue(column.Name, out int width))
                {
                    css.Add($"max-width:{width}ch");
                }

                if (column is not null && !styled.Wraps.Contains(column.Name) && !styled.Widths.ContainsKey(column.Name))
                {
                    css.Add("white-space:nowrap");
                }

                sb.Append("<td");
                if (cell.Span > 1)
                {
                    sb.Append(CultureInfo.InvariantCulture, $" colspan=\"{cell.Span}\"");
                }

                if (column?.Type is "number" or "float")
                {
                    sb.Append(" class=\"num\"");
                }

                if (cell.Value is decimal or double)
                {
                    sb.Append(" data-value=\"").Append(Convert.ToString(cell.Value, CultureInfo.InvariantCulture)).Append('"');
                }
                else if (cell.Value is DateOnly or DateTime)
                {
                    sb.Append(" data-value=\"").Append(Esc(cell.Text)).Append('"');
                }

                if (css.Count > 0)
                {
                    sb.Append(" style=\"").Append(string.Join(';', css)).Append('"');
                }

                sb.Append('>');
                if (column is not null && styled.Sparks.Contains(column.Name))
                {
                    sb.Append(Spark(cell.Value));
                }
                else
                {
                    sb.Append(Esc(cell.Text));
                }

                if (cell.Style?.Bar is double share && column is not null)
                {
                    string color = styled.Bars.GetValueOrDefault(column.Name, Palette.Bar);
                    sb.Append(CultureInfo.InvariantCulture, $"<span class=\"track\"><span class=\"bar\" style=\"width:{Math.Round(Math.Clamp(share, 0, 1) * 100, 1)}%;background:{color}\"></span></span>");
                }

                sb.Append("</td>");
            }

            sb.Append("</tr>\n");
        }

        sb.Append("</tbody>\n");
        if (table.Notes is { Count: > 0 } || table.Source is not null)
        {
            sb.Append("<tfoot>\n");
            foreach (string note in table.Notes ?? [])
            {
                sb.Append(CultureInfo.InvariantCulture, $"<tr><td colspan=\"{Math.Max(1, n)}\">").Append(Esc(note)).Append("</td></tr>\n");
            }

            if (table.Source is { } source)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<tr><td colspan=\"{Math.Max(1, n)}\">Source: ").Append(Esc(source)).Append("</td></tr>\n");
            }

            sb.Append("</tfoot>\n");
        }

        sb.Append("</table>");
        if (interactive)
        {
            sb.Append('\n').Append(Script);
        }

        return sb.ToString();
    }

    /// <summary>A sparkline as a small inline SVG.</summary>
    private static string Spark(object? value)
    {
        if (value is not System.Collections.IEnumerable list || value is string)
        {
            return "";
        }

        var numbers = list.Cast<object?>().Select(Data.Number).ToList();
        var known = numbers.OfType<decimal>().ToList();
        if (known.Count < 2)
        {
            return Esc(Layout.Sparkline(value));
        }

        decimal min = known.Min();
        decimal max = known.Max();
        const double w = 80, h = 18;
        var points = new List<string>();
        for (int i = 0; i < numbers.Count; i++)
        {
            if (numbers[i] is decimal v)
            {
                double x = numbers.Count == 1 ? 0 : i * w / (numbers.Count - 1);
                double y = max == min ? h / 2 : h - 1 - ((double)((v - min) / (max - min)) * (h - 2));
                points.Add(string.Create(CultureInfo.InvariantCulture, $"{x:0.#},{y:0.#}"));
            }
        }

        return $"<svg width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\" role=\"img\" aria-label=\"{Esc(Layout.Sparkline(value))}\"><polyline fill=\"none\" stroke=\"#257de0\" stroke-width=\"1.5\" points=\"{string.Join(' ', points)}\"/></svg>";
    }

    private static string Esc(string text) => WebUtility.HtmlEncode(text);
}

/// <summary>A plain Markdown table: spanners and colours are left out, totals stay.</summary>
internal static class MarkdownTable
{
    public static string Write(DocTable table)
    {
        var sb = new StringBuilder();
        if (table.Title is { } title)
        {
            sb.Append("**").Append(title).Append("**");
            if (table.Subtitle is { } subtitle)
            {
                sb.Append("  \n").Append(subtitle);
            }

            sb.Append("\n\n");
        }

        sb.Append("| ").Append(string.Join(" | ", table.Columns.Select(c => Cell(c.Label)))).Append(" |\n");
        sb.Append("| ").Append(string.Join(" | ", table.Columns.Select(c => c.Align switch { "right" => "---:", "center" => ":---:", _ => "---" }))).Append(" |\n");
        foreach (var row in table.Rows)
        {
            if (row.Kind == "group")
            {
                sb.Append("| **").Append(Cell(row.Cells.Count > 0 ? row.Cells[0].Text : "")).Append("** |")
                    .Append(string.Concat(Enumerable.Repeat(" |", Math.Max(0, table.Columns.Count - 1)))).Append('\n');
                continue;
            }

            bool bold = row.Kind is "subtotal" or "total";
            sb.Append("| ").Append(string.Join(" | ", row.Cells.Select(c => c.Text.Length == 0 ? "" : bold || c.Style?.Bold == true ? $"**{Cell(c.Text)}**" : Cell(c.Text)))).Append(" |\n");
        }

        foreach (string note in table.Notes ?? [])
        {
            sb.Append('\n').Append(note).Append('\n');
        }

        if (table.Source is { } source)
        {
            sb.Append("\nSource: ").Append(source).Append('\n');
        }

        return sb.ToString().TrimEnd('\n');
    }

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
