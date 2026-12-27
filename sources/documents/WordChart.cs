using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes a <see cref="ChartPlot"/> as a chart of Word's own (DrawingML), with the workbook its data stands in, so
/// that Word's chart tools and "Edit Data" work on it.
/// </summary>
internal sealed class WordChart
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";
    public const string WorkbookType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string Relation = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    public const string WorkbookRelation = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/package";
    public const string Namespace = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
    private const string PlaceAxis = "111111111";
    private const string ValueAxis = "222222222";

    private readonly ChartPlot plot;
    private readonly string font;
    private readonly StringBuilder sb = new();

    private WordChart(ChartPlot plot, string font)
    {
        this.plot = plot;
        this.font = DocxWriter.X(font);
    }

    /// <summary>The chart part, whose relationship rId1 is the workbook, and the workbook.</summary>
    public static (string Chart, byte[] Workbook) Write(ChartPlot plot, string font)
    {
        var chart = new WordChart(plot, font);
        return (chart.Chart(), chart.Workbook());
    }

    // ----- the chart -----

    private string Chart()
    {
        sb.Append(Head).Append("<c:chartSpace xmlns:c=\"").Append(Namespace)
            .Append("\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">")
            .Append("<c:date1904 val=\"0\"/><c:roundedCorners val=\"0\"/><c:chart>");
        Title();
        sb.Append("<c:plotArea><c:layout/>");

        // Word draws areas behind bars, and bars behind lines, in whatever order they are listed
        foreach (string mark in new[] { "area", "bars", "line" })
        {
            var groups = plot.Series.Select((s, i) => (Series: s, Index: i))
                .Where(s => (s.Series.Mark == "points" ? "line" : s.Series.Mark) == mark).GroupBy(s => s.Series.Stacked).OrderByDescending(g => g.Key);
            foreach (var group in groups)
            {
                Group(mark, group.Key, [.. group]);
            }
        }

        Axes();
        sb.Append("<c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr></c:plotArea>");
        Legend();
        sb.Append("<c:plotVisOnly val=\"1\"/><c:dispBlanksAs val=\"").Append(plot.Series.Any(s => s.Mark == "line") ? "span" : "gap").Append("\"/></c:chart><c:spPr>")
            .Append(plot.Background is { } back ? Fill(back) : "<a:noFill/>").Append("<a:ln><a:noFill/></a:ln></c:spPr>")
            .Append(TextProperties(900, plot.Muted)).Append("<c:externalData r:id=\"rId1\"><c:autoUpdate val=\"0\"/></c:externalData></c:chartSpace>");
        return sb.ToString();
    }

    private void Title()
    {
        if (plot.Title is not null || plot.Subtitle is not null)
        {
            sb.Append("<c:title><c:tx><c:rich><a:bodyPr/><a:lstStyle/>")
                .Append(plot.Title is null ? "" : Line(plot.Title, 1200, plot.Ink, bold: true))
                .Append(plot.Subtitle is null ? "" : Line(plot.Subtitle, 900, plot.Muted, bold: false))
                .Append("</c:rich></c:tx><c:overlay val=\"0\"/></c:title>");
        }

        sb.Append("<c:autoTitleDeleted val=\"").Append(plot.Title is null && plot.Subtitle is null ? 1 : 0).Append("\"/>");
    }

    private void Group(string mark, bool stacked, List<(PlotSeries Series, int Index)> group)
    {
        bool scatter = plot.Places == PlotAxis.Numbers;
        string element = mark switch { "area" => "areaChart", "bars" => "barChart", _ => scatter ? "scatterChart" : "lineChart" };
        sb.Append("<c:").Append(element).Append('>');
        if (mark == "bars")
        {
            sb.Append("<c:barDir val=\"").Append(plot.Horizontal ? "bar" : "col").Append("\"/><c:grouping val=\"").Append(stacked ? "stacked" : "clustered").Append("\"/>");
        }
        else
        {
            sb.Append(scatter ? "<c:scatterStyle val=\"lineMarker\"/>" : $"<c:grouping val=\"{(stacked ? "stacked" : "standard")}\"/>");
        }

        sb.Append("<c:varyColors val=\"0\"/>");
        foreach (var (series, index) in group)
        {
            Series(series, index, scatter);
        }

        if (mark == "bars")
        {
            // bars that never share a category stand in its middle, one over the other, and not side by side
            bool alone = !stacked && Enumerable.Range(0, plot.Categories.Count).All(i => group.Count(g => g.Series.Values[i] is not null) <= 1);
            sb.Append("<c:gapWidth val=\"80\"/><c:overlap val=\"").Append(stacked || alone ? 100 : -5).Append("\"/>");
        }
        else if (element == "lineChart")
        {
            sb.Append("<c:marker val=\"1\"/>");
        }

        sb.Append("<c:axId val=\"" + PlaceAxis + "\"/><c:axId val=\"" + ValueAxis + "\"/></c:").Append(element).Append('>');
    }

    private void Series(PlotSeries s, int index, bool scatter)
    {
        int column = index + 1, rows = plot.Count;
        sb.Append(CultureInfo.InvariantCulture, $"<c:ser><c:idx val=\"{index}\"/><c:order val=\"{index}\"/><c:tx><c:strRef><c:f>{Reference(column, 0, 0)}</c:f>")
            .Append("<c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>").Append(DocxWriter.X(s.Name)).Append("</c:v></c:pt></c:strCache></c:strRef></c:tx><c:spPr>");
        sb.Append(s.Mark switch
        {
            "bars" => Fill(s.Color),
            "area" => Fill(s.Color, s.Stacked ? 85 : 35) + "<a:ln><a:noFill/></a:ln>",
            "points" => "<a:ln w=\"19050\"><a:noFill/></a:ln>",
            _ => $"<a:ln w=\"22225\" cap=\"rnd\">{Fill(s.Color)}<a:round/></a:ln>",
        }).Append("</c:spPr>");
        if (s.Mark == "bars")
        {
            sb.Append("<c:invertIfNegative val=\"0\"/>");
            if (plot.LabelFormat is { } format)
            {
                sb.Append("<c:dLbls><c:numFmt formatCode=\"").Append(DocxWriter.X(format)).Append("\" sourceLinked=\"0\"/><c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr>")
                    .Append(TextProperties(900, plot.Ink)).Append("<c:dLblPos val=\"outEnd\"/><c:showLegendKey val=\"0\"/><c:showVal val=\"1\"/><c:showCatName val=\"0\"/>")
                    .Append("<c:showSerName val=\"0\"/><c:showPercent val=\"0\"/><c:showBubbleSize val=\"0\"/></c:dLbls>");
            }
        }
        else if (s.Mark is "line" or "points")
        {
            sb.Append(s.Dots
                ? $"<c:marker><c:symbol val=\"circle\"/><c:size val=\"6\"/><c:spPr>{Fill(s.Color)}<a:ln w=\"9525\">{Fill(plot.Background ?? "FFFFFF")}</a:ln></c:spPr></c:marker>"
                : "<c:marker><c:symbol val=\"none\"/></c:marker>");
        }

        if (scatter)
        {
            sb.Append("<c:xVal>");
            Numbers(Reference(0, 1, rows), plot.DateNumbers ? "yyyy\\-mm\\-dd" : "General", plot.Numbers.Select(v => (double?)v));
            sb.Append("</c:xVal><c:yVal>");
            Numbers(Reference(column, 1, rows), "General", s.Values);
            sb.Append("</c:yVal>");
        }
        else
        {
            sb.Append("<c:cat>");
            if (plot.Places == PlotAxis.Days)
            {
                Numbers(Reference(0, 1, rows), "yyyy\\-mm\\-dd", plot.Days.Select(d => (double?)ChartPlot.Serial(d)));
            }
            else
            {
                sb.Append("<c:strRef><c:f>").Append(Reference(0, 1, rows)).Append("</c:f><c:strCache><c:ptCount val=\"").Append(rows).Append("\"/>");
                for (int i = 0; i < rows; i++)
                {
                    sb.Append("<c:pt idx=\"").Append(i).Append("\"><c:v>").Append(DocxWriter.X(plot.Categories[i])).Append("</c:v></c:pt>");
                }

                sb.Append("</c:strCache></c:strRef>");
            }

            sb.Append("</c:cat><c:val>");
            Numbers(Reference(column, 1, rows), "General", s.Values);
            sb.Append("</c:val>");
        }

        sb.Append(s.Mark is "line" or "points" ? "<c:smooth val=\"0\"/></c:ser>" : "</c:ser>");
    }

    private void Numbers(string reference, string format, IEnumerable<double?> values)
    {
        var list = values.ToList();
        sb.Append("<c:numRef><c:f>").Append(reference).Append("</c:f><c:numCache><c:formatCode>").Append(format).Append("</c:formatCode><c:ptCount val=\"").Append(list.Count).Append("\"/>");
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is double v)
            {
                sb.Append("<c:pt idx=\"").Append(i).Append("\"><c:v>").Append(Number(v)).Append("</c:v></c:pt>");
            }
        }

        sb.Append("</c:numCache></c:numRef>");
    }

    private void Axes()
    {
        bool bars = plot.Series.Any(s => s.Mark == "bars");
        string places = plot.Places switch { PlotAxis.Categories => "catAx", PlotAxis.Days => "dateAx", _ => "valAx" };
        string crosses = plot.LogY || plot.LogX ? "min" : "autoZero";

        // categories at the left run down from the top, as Sinew writes them; the numbers then stay below
        sb.Append("<c:").Append(places).Append("><c:axId val=\"" + PlaceAxis + "\"/><c:scaling>").Append(plot.LogX ? "<c:logBase val=\"10\"/>" : "")
            .Append("<c:orientation val=\"").Append(plot.Horizontal ? "maxMin" : "minMax").Append("\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"").Append(plot.Horizontal ? 'l' : 'b').Append("\"/>");
        AxisTitle(plot.PlaceTitle, plot.Horizontal);
        sb.Append("<c:numFmt formatCode=\"").Append(DocxWriter.X(plot.PlaceFormat)).Append("\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"low\"/>")
            .Append($"<c:spPr><a:ln w=\"9525\">{Fill(plot.Axis)}</a:ln></c:spPr>").Append(TextProperties(900, plot.Muted))
            .Append("<c:crossAx val=\"" + ValueAxis + "\"/><c:crosses val=\"").Append(plot.LogY ? "min" : "autoZero").Append("\"/>");
        switch (plot.Places)
        {
            case PlotAxis.Categories:
                sb.Append("<c:auto val=\"0\"/><c:lblAlgn val=\"ctr\"/><c:lblOffset val=\"100\"/><c:noMultiLvlLbl val=\"1\"/>");
                break;
            case PlotAxis.Days:
                string unit = plot.PlaceFormat == "yyyy" && plot.Days.All(d => d.DayOfYear == 1) ? "years" : plot.Days.All(d => d.Day == 1) ? "months" : "days";
                sb.Append("<c:auto val=\"0\"/><c:lblOffset val=\"100\"/><c:baseTimeUnit val=\"").Append(unit).Append("\"/>");
                Steps();
                break;
            default:
                sb.Append("<c:crossBetween val=\"midCat\"/>");
                if (plot.DateNumbers && plot.Days[^1].DayNumber - plot.Days[0].DayNumber is > 5 and var span)
                {
                    sb.Append("<c:majorUnit val=\"").Append((span + 5) / 6).Append("\"/>");
                }

                break;
        }

        sb.Append("</c:").Append(places).Append("><c:valAx><c:axId val=\"" + ValueAxis + "\"/><c:scaling>").Append((plot.Horizontal ? plot.LogX : plot.LogY) ? "<c:logBase val=\"10\"/>" : "")
            .Append("<c:orientation val=\"minMax\"/>");
        if (plot.Series.Any(s => s.Mark is "bars" or "area"))
        {
            // Word would start bars near their values when those lie close together
            var values = plot.Series.SelectMany(s => s.Values).OfType<double>().ToList();
            sb.Append(values.All(v => v <= 0) && values.Any(v => v < 0) ? "<c:max val=\"0\"/>" : values.All(v => v >= 0) ? "<c:min val=\"0\"/>" : "");
        }

        sb.Append("</c:scaling><c:delete val=\"0\"/><c:axPos val=\"").Append(plot.Horizontal ? 'b' : 'l').Append("\"/>");
        if (plot.GridLines)
        {
            sb.Append($"<c:majorGridlines><c:spPr><a:ln w=\"9525\">{Fill(plot.Grid)}</a:ln></c:spPr></c:majorGridlines>");
        }

        AxisTitle(plot.ValueTitle, !plot.Horizontal);
        sb.Append("<c:numFmt formatCode=\"").Append(DocxWriter.X(plot.ValueFormat)).Append("\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"")
            .Append(plot.Horizontal ? "nextTo" : "low").Append("\"/><c:spPr><a:ln><a:noFill/></a:ln></c:spPr>").Append(TextProperties(900, plot.Muted))
            .Append("<c:crossAx val=\"" + PlaceAxis + "\"/><c:crosses val=\"").Append(plot.Horizontal ? "max" : crosses).Append("\"/><c:crossBetween val=\"")
            .Append(bars || plot.Places == PlotAxis.Categories ? "between" : "midCat").Append("\"/></c:valAx>");
    }

    /// <summary>At most about seven dates along the axis, on whole days, months or years.</summary>
    private void Steps()
    {
        int span = plot.Days[^1].DayNumber - plot.Days[0].DayNumber;
        var (unit, length) = plot.PlaceFormat switch { "yyyy" => ("years", 365), "mmm yyyy" => ("months", 30), _ => ("days", 1) };
        int step = Math.Max(1, (int)Math.Ceiling(span / 6.0 / length));
        sb.Append("<c:majorUnit val=\"").Append(step).Append("\"/><c:majorTimeUnit val=\"").Append(unit).Append("\"/>");
    }

    private void AxisTitle(string title, bool upright)
    {
        if (title.Length > 0)
        {
            sb.Append("<c:title><c:tx><c:rich><a:bodyPr").Append(upright ? " rot=\"-5400000\" vert=\"horz\"" : "").Append("/><a:lstStyle/>")
                .Append(Line(title, 900, plot.Muted, bold: false)).Append("</c:rich></c:tx><c:overlay val=\"0\"/></c:title>");
        }
    }

    private void Legend()
    {
        if (!plot.HasLegend)
        {
            return;
        }

        sb.Append("<c:legend><c:legendPos val=\"").Append(plot.Legend == "bottom" ? 'b' : 't').Append("\"/>");
        var seen = new HashSet<string>();
        for (int i = 0; i < plot.Series.Count; i++)
        {
            if (!seen.Add(plot.Series[i].Name))
            {
                sb.Append("<c:legendEntry><c:idx val=\"").Append(i).Append("\"/><c:delete val=\"1\"/></c:legendEntry>");
            }
        }

        sb.Append("<c:overlay val=\"0\"/>").Append(TextProperties(900, plot.Muted)).Append("</c:legend>");
    }

    private string Line(string text, int size, string color, bool bold)
        => $"<a:p><a:pPr><a:defRPr sz=\"{size}\" b=\"{(bold ? 1 : 0)}\"/></a:pPr><a:r><a:rPr sz=\"{size}\" b=\"{(bold ? 1 : 0)}\">{Fill(color)}<a:latin typeface=\"{font}\"/></a:rPr><a:t>{DocxWriter.X(text)}</a:t></a:r></a:p>";

    private string TextProperties(int size, string color)
        => $"<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"{size}\" b=\"0\">{Fill(color)}<a:latin typeface=\"{font}\"/></a:defRPr></a:pPr><a:endParaRPr lang=\"en-US\"/></a:p></c:txPr>";

    private static string Fill(string color, int percent = 100)
        => percent == 100 ? $"<a:solidFill><a:srgbClr val=\"{color}\"/></a:solidFill>"
            : $"<a:solidFill><a:srgbClr val=\"{color}\"><a:alpha val=\"{percent * 1000}\"/></a:srgbClr></a:solidFill>";

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    // ----- the workbook -----

    /// <summary>A column's cells: its title (row 0), or its rows from 1.</summary>
    private static string Reference(int column, int from, int to)
        => from == to ? $"Sheet1!${Letters(column)}${from + 1}" : $"Sheet1!${Letters(column)}${from + 1}:${Letters(column)}${to + 1}";

    private static string Letters(int column) => (column >= 26 ? Letters((column / 26) - 1) : "") + (char)('A' + (column % 26));

    private byte[] Workbook()
    {
        var rows = new List<StringBuilder>();
        void Cell(int column, int row, string xml)
        {
            while (rows.Count <= row)
            {
                rows.Add(new StringBuilder());
            }

            rows[row].Append("<c r=\"").Append(Letters(column)).Append(row + 1).Append('"').Append(xml).Append("</c>");
        }

        void Text(int column, int row, string text) => Cell(column, row, " t=\"inlineStr\"><is><t xml:space=\"preserve\">" + DocxWriter.X(text) + "</t></is>");
        void Value(int column, int row, double value, bool date = false) => Cell(column, row, (date ? " s=\"1\"" : "") + "><v>" + Number(value) + "</v>");
        Text(0, 0, plot.PlaceTitle);
        for (int i = 0; i < plot.Count; i++)
        {
            switch (plot.Places)
            {
                case PlotAxis.Categories:
                    Text(0, i + 1, plot.Categories[i]);
                    break;
                case PlotAxis.Days:
                    Value(0, i + 1, ChartPlot.Serial(plot.Days[i]), date: true);
                    break;
                default:
                    Value(0, i + 1, plot.Numbers[i], plot.DateNumbers);
                    break;
            }
        }

        for (int n = 0; n < plot.Series.Count; n++)
        {
            Text(n + 1, 0, plot.Series[n].Name);
            for (int i = 0; i < plot.Count; i++)
            {
                if (plot.Series[n].Values[i] is double v)
                {
                    Value(n + 1, i + 1, v);
                }
            }
        }

        const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string Rels = "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">";
        const string Type = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Zip.Add(zip, "[Content_Types].xml", Head + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
                + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                + "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>");
            Zip.Add(zip, "_rels/.rels", Head + Rels + "<Relationship Id=\"rId1\" Type=\"" + Type + "officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Zip.Add(zip, "xl/workbook.xml", Head + "<workbook xmlns=\"" + Main + "\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Sheet1\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Zip.Add(zip, "xl/_rels/workbook.xml.rels", Head + Rels + "<Relationship Id=\"rId1\" Type=\"" + Type + "worksheet\" Target=\"worksheets/sheet1.xml\"/>"
                + "<Relationship Id=\"rId2\" Type=\"" + Type + "styles\" Target=\"styles.xml\"/></Relationships>");
            Zip.Add(zip, "xl/styles.xml", Head + "<styleSheet xmlns=\"" + Main + "\"><numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"yyyy\\-mm\\-dd\"/></numFmts>"
                + "<fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
                + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/></cellXfs></styleSheet>");
            Zip.Add(zip, "xl/worksheets/sheet1.xml", Head + "<worksheet xmlns=\"" + Main + "\"><cols><col min=\"1\" max=\"" + (plot.Series.Count + 1).ToString(CultureInfo.InvariantCulture)
                + "\" width=\"14\" customWidth=\"1\"/></cols><sheetData>" + string.Concat(rows.Select((r, i) => $"<row r=\"{i + 1}\">{r}</row>")) + "</sheetData></worksheet>");
        }

        return stream.ToArray();
    }
}
