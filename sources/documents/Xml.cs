using System.Globalization;
using System.Text;

namespace SinewPlugins.Documents;

/// <summary>The fixed parts of a .docx package: content types, relationships, styles, numbering and settings.</summary>
internal static class Xml
{
    private const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";

    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static string ContentTypes(bool header, bool footer) => Head
        + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
        + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
        + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
        + "<Default Extension=\"png\" ContentType=\"image/png\"/>"
        + "<Default Extension=\"jpeg\" ContentType=\"image/jpeg\"/>"
        + "<Default Extension=\"svg\" ContentType=\"image/svg+xml\"/>"
        + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"
        + "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>"
        + "<Override PartName=\"/word/settings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml\"/>"
        + "<Override PartName=\"/word/numbering.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml\"/>"
        + "<Override PartName=\"/word/footnotes.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml\"/>"
        + (header ? "<Override PartName=\"/word/header1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml\"/>" : "")
        + (footer ? "<Override PartName=\"/word/footer1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml\"/>" : "")
        + "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>"
        + "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>"
        + "</Types>";

    public const string RootRels = Head
        + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>"
        + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>"
        + "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/>"
        + "</Relationships>";

    public static string Core(string? title, IReadOnlyList<string> authors, string? subject) => Head
        + "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\""
        + " xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
        + (title is null ? "" : $"<dc:title>{DocxWriter.X(title)}</dc:title>")
        + (subject is null ? "" : $"<dc:subject>{DocxWriter.X(subject)}</dc:subject>")
        + (authors.Count == 0 ? "" : $"<dc:creator>{DocxWriter.X(string.Join("; ", authors))}</dc:creator>")
        + "</cp:coreProperties>";

    public const string App = Head
        + "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>Sinew documents plugin</Application></Properties>";

    public const string DocumentStart = Head
        + "<w:document xmlns:w=\"" + W + "\" xmlns:r=\"" + R + "\""
        + " xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\""
        + " xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\""
        + " xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><w:body>";

    public static string DocumentRels(IEnumerable<(string Id, string Type, string Target, bool External)> relations, bool header, bool footer)
    {
        var sb = new StringBuilder(Head + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        void Rel(string id, string type, string target, bool external = false)
            => sb.Append("<Relationship Id=\"").Append(id).Append("\" Type=\"").Append(type).Append("\" Target=\"").Append(DocxWriter.X(target)).Append('"')
                .Append(external ? " TargetMode=\"External\"" : "").Append("/>");
        const string Base = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        Rel("rId1", Base + "styles", "styles.xml");
        Rel("rId2", Base + "settings", "settings.xml");
        Rel("rId3", Base + "numbering", "numbering.xml");
        Rel("rId4", Base + "footnotes", "footnotes.xml");
        if (header)
        {
            Rel("rIdHeader", Base + "header", "header1.xml");
        }

        if (footer)
        {
            Rel("rIdFooter", Base + "footer", "footer1.xml");
        }

        foreach (var (id, type, target, external) in relations)
        {
            Rel(id, type, target, external);
        }

        return sb.Append("</Relationships>").ToString();
    }

    public static string Settings(string lang) => Head
        + "<w:settings xmlns:w=\"" + W + "\"><w:defaultTabStop w:val=\"720\"/><w:characterSpacingControl w:val=\"doNotCompress\"/>"
        + "<w:footnotePr><w:footnote w:id=\"-1\"/><w:footnote w:id=\"0\"/></w:footnotePr>"
        + "<w:compat><w:compatSetting w:name=\"compatibilityMode\" w:uri=\"http://schemas.microsoft.com/office/word\" w:val=\"15\"/></w:compat>"
        + $"<w:themeFontLang w:val=\"{Lang(lang)}\"/></w:settings>";

    private static string Lang(string lang) => lang switch
    {
        "en" => "en-GB",
        "pl" => "pl-PL",
        "de" => "de-DE",
        "fr" => "fr-FR",
        "es" => "es-ES",
        _ => lang,
    };

    public static string Footnotes(IEnumerable<string> notes) => Head
        + "<w:footnotes xmlns:w=\"" + W + "\" xmlns:r=\"" + R + "\">"
        + "<w:footnote w:type=\"separator\" w:id=\"-1\"><w:p><w:pPr><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr><w:r><w:separator/></w:r></w:p></w:footnote>"
        + "<w:footnote w:type=\"continuationSeparator\" w:id=\"0\"><w:p><w:pPr><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr><w:r><w:continuationSeparator/></w:r></w:p></w:footnote>"
        + string.Concat(notes) + "</w:footnotes>";

    public static string HeaderFooter(string tag, string text, bool pageNumber, string align)
    {
        string runs = text.Length == 0 ? "" : $"<w:r><w:t xml:space=\"preserve\">{DocxWriter.X(text)}</w:t></w:r>";
        string page = "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> PAGE </w:instrText></w:r>"
            + "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>1</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";
        string content = pageNumber && text.Length > 0 ? runs + "<w:r><w:tab/></w:r>" + page : pageNumber ? page : runs;
        string tabs = pageNumber && text.Length > 0 ? "<w:tabs><w:tab w:val=\"right\" w:pos=\"9360\"/></w:tabs>" : "";
        return Head + $"<w:{tag} xmlns:w=\"{W}\" xmlns:r=\"{R}\"><w:p><w:pPr><w:pStyle w:val=\"{(tag == "hdr" ? "Header" : "Footer")}\"/>{tabs}<w:jc w:val=\"{align}\"/></w:pPr>{content}</w:p></w:{tag}>";
    }

    public static string Numbering(IReadOnlyList<string> instances)
    {
        var sb = new StringBuilder(Head + "<w:numbering xmlns:w=\"" + W + "\">");
        string[] bullets = ["•", "◦", "▪"];
        sb.Append("<w:abstractNum w:abstractNumId=\"1\"><w:multiLevelType w:val=\"hybridMultilevel\"/>");
        for (int i = 0; i < 9; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<w:lvl w:ilvl=\"{i}\"><w:start w:val=\"1\"/><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"{bullets[i % 3]}\"/><w:lvlJc w:val=\"left\"/>")
                .Append(CultureInfo.InvariantCulture, $"<w:pPr><w:ind w:left=\"{360 * (i + 1)}\" w:hanging=\"360\"/></w:pPr></w:lvl>");
        }

        sb.Append("</w:abstractNum><w:abstractNum w:abstractNumId=\"2\"><w:multiLevelType w:val=\"hybridMultilevel\"/>");
        string[] formats = ["decimal", "lowerLetter", "lowerRoman"];
        for (int i = 0; i < 9; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<w:lvl w:ilvl=\"{i}\"><w:start w:val=\"1\"/><w:numFmt w:val=\"{formats[i % 3]}\"/><w:lvlText w:val=\"%{i + 1}.\"/><w:lvlJc w:val=\"left\"/>")
                .Append(CultureInfo.InvariantCulture, $"<w:pPr><w:ind w:left=\"{400 * (i + 1)}\" w:hanging=\"400\"/></w:pPr></w:lvl>");
        }

        sb.Append("</w:abstractNum>");
        for (int i = 0; i < instances.Count; i++)
        {
            // every list is an instance of its own, so numbered lists start again from 1
            sb.Append(CultureInfo.InvariantCulture, $"<w:num w:numId=\"{i + 1}\"><w:abstractNumId w:val=\"{instances[i]}\"/>")
                .Append("<w:lvlOverride w:ilvl=\"0\"><w:startOverride w:val=\"1\"/></w:lvlOverride></w:num>");
        }

        return sb.Append("</w:numbering>").ToString();
    }

    public static string Styles(Options o)
    {
        string font = DocxWriter.X(o.Font ?? "Cambria");
        int size = (int)Math.Round(o.Size * 2);
        string lang = Lang(o.Lang);
        var sb = new StringBuilder(Head + "<w:styles xmlns:w=\"" + W + "\">");
        sb.Append($"<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"{font}\" w:hAnsi=\"{font}\" w:eastAsia=\"{font}\" w:cs=\"{font}\"/>")
            .Append($"<w:sz w:val=\"{size}\"/><w:szCs w:val=\"{size}\"/><w:lang w:val=\"{lang}\"/></w:rPr></w:rPrDefault>")
            .Append("<w:pPrDefault><w:pPr><w:spacing w:after=\"120\" w:line=\"276\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>");

        void Style(string id, string name, string pPr, string rPr, string type = "paragraph", string? basedOn = "Normal", string? next = null, int? outline = null, bool qFormat = true)
        {
            sb.Append($"<w:style w:type=\"{type}\" w:styleId=\"{id}\"><w:name w:val=\"{name}\"/>");
            if (basedOn is not null)
            {
                sb.Append($"<w:basedOn w:val=\"{basedOn}\"/>");
            }

            if (next is not null)
            {
                sb.Append($"<w:next w:val=\"{next}\"/>");
            }

            if (qFormat)
            {
                sb.Append("<w:qFormat/>");
            }

            if (pPr.Length > 0 || outline is not null)
            {
                sb.Append("<w:pPr>").Append(pPr).Append(outline is int ol ? $"<w:outlineLvl w:val=\"{ol}\"/>" : "").Append("</w:pPr>");
            }

            if (rPr.Length > 0)
            {
                sb.Append("<w:rPr>").Append(rPr).Append("</w:rPr>");
            }

            sb.Append("</w:style>");
        }

        string Sz(double factor) => $"<w:sz w:val=\"{(int)Math.Round(size * factor)}\"/><w:szCs w:val=\"{(int)Math.Round(size * factor)}\"/>";
        const string Ink = "<w:color w:val=\"1D1D1F\"/>";
        Style("Normal", "Normal", "<w:jc w:val=\"both\"/>", "", basedOn: null);
        Style("Title", "Title", "<w:spacing w:before=\"240\" w:after=\"120\"/><w:jc w:val=\"center\"/>", "<w:b/>" + Ink + Sz(1.9), next: "Normal");
        Style("Subtitle", "Subtitle", "<w:spacing w:after=\"200\"/><w:jc w:val=\"center\"/>", "<w:color w:val=\"5B5B66\"/>" + Sz(1.3), next: "Normal");
        Style("Author", "Author", "<w:spacing w:before=\"120\" w:after=\"60\"/><w:jc w:val=\"center\"/>", Sz(1.1));
        Style("Date", "Date", "<w:spacing w:after=\"360\"/><w:jc w:val=\"center\"/>", "<w:color w:val=\"5B5B66\"/>");
        Style("AbstractTitle", "Abstract Title", "<w:keepNext/><w:spacing w:before=\"120\" w:after=\"60\"/><w:jc w:val=\"center\"/>", "<w:b/>" + Sz(0.9));
        Style("Abstract", "Abstract", "<w:spacing w:after=\"360\"/><w:ind w:left=\"720\" w:right=\"720\"/>", Sz(0.9));
        double[] headingSizes = [1.45, 1.2, 1.05, 1.0, 1.0, 1.0];
        for (int i = 1; i <= 6; i++)
        {
            string pageBreak = i == 1 && o.Template == "report" ? "<w:pageBreakBefore/>" : "";
            Style($"Heading{i}", $"heading {i}", $"<w:keepNext/><w:keepLines/>{pageBreak}<w:spacing w:before=\"{(i == 1 ? 360 : 240)}\" w:after=\"120\"/><w:jc w:val=\"left\"/>",
                "<w:b/>" + (i >= 5 ? "<w:i/>" : "") + Ink + Sz(headingSizes[i - 1]), next: "Normal", outline: i - 1);
        }

        Style("TOCHeading", "TOC Heading", "<w:keepNext/><w:spacing w:before=\"240\" w:after=\"120\"/>", "<w:b/>" + Sz(1.45), next: "Normal");
        for (int i = 1; i <= 3; i++)
        {
            Style($"TOC{i}", $"toc {i}", $"<w:spacing w:after=\"60\"/><w:ind w:left=\"{(i - 1) * 360}\"/><w:jc w:val=\"left\"/>", i == 1 ? "<w:b/>" : "", qFormat: false);
        }

        Style("ListParagraph", "List Paragraph", "<w:spacing w:after=\"60\"/><w:contextualSpacing/>", "");
        Style("Quote", "Quote", "<w:pBdr><w:left w:val=\"single\" w:sz=\"18\" w:space=\"8\" w:color=\"D0D0D6\"/></w:pBdr><w:ind w:left=\"567\" w:right=\"567\"/>", "<w:color w:val=\"3A3A40\"/>");
        Style("Code", "Code", "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F5F5F7\"/><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/><w:ind w:left=\"113\" w:right=\"113\"/><w:jc w:val=\"left\"/>",
            "<w:rFonts w:ascii=\"Consolas\" w:hAnsi=\"Consolas\" w:cs=\"Consolas\"/>" + Sz(0.82));
        Style("CodeEnd", "Code End", "<w:spacing w:after=\"120\" w:line=\"120\" w:lineRule=\"exact\"/>", "", qFormat: false);
        Style("Equation", "Equation", "<w:spacing w:before=\"120\" w:after=\"120\"/><w:jc w:val=\"left\"/>", "");
        Style("Picture", "Picture", "<w:spacing w:before=\"240\" w:after=\"60\"/><w:jc w:val=\"center\"/>", "");
        Style("Caption", "caption", "<w:spacing w:after=\"240\"/><w:jc w:val=\"center\"/>", Sz(0.9), next: "Normal");
        Style("TableCaption", "Table Caption", "<w:keepNext/><w:spacing w:before=\"240\" w:after=\"80\"/><w:jc w:val=\"center\"/>", Sz(0.9), next: "Normal");
        Style("TableHeader", "Table Header", "<w:keepNext/><w:spacing w:before=\"40\" w:after=\"40\" w:line=\"240\" w:lineRule=\"auto\"/>", Sz(0.9), qFormat: false);
        Style("TableText", "Table Text", "<w:spacing w:before=\"30\" w:after=\"30\" w:line=\"240\" w:lineRule=\"auto\"/>", Sz(0.9), qFormat: false);
        Style("TableNote", "Table Note", "<w:spacing w:before=\"40\" w:after=\"0\"/><w:jc w:val=\"center\"/>", "<w:color w:val=\"5B5B66\"/>" + Sz(0.78), qFormat: false);
        Style("AfterTable", "After Table", "<w:spacing w:after=\"120\" w:line=\"120\" w:lineRule=\"exact\"/>", "", qFormat: false);
        Style("Bibliography", "Bibliography", "<w:tabs><w:tab w:val=\"left\" w:pos=\"567\"/></w:tabs><w:ind w:left=\"567\" w:hanging=\"567\"/><w:jc w:val=\"left\"/>", Sz(0.95));
        Style("SourcesHeading", "Sources Heading", "<w:keepNext/><w:pBdr><w:top w:val=\"single\" w:sz=\"4\" w:space=\"4\" w:color=\"E3E3E8\"/></w:pBdr><w:spacing w:before=\"480\" w:after=\"40\"/>", "<w:b/><w:color w:val=\"5B5B66\"/>" + Sz(0.75));
        Style("Sources", "Sources", "<w:spacing w:after=\"0\"/><w:jc w:val=\"left\"/>", "<w:color w:val=\"5B5B66\"/>" + Sz(0.75));
        Style("FootnoteText", "footnote text", "<w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/>", Sz(0.82), qFormat: false);
        Style("Header", "header", "<w:jc w:val=\"right\"/>", "<w:color w:val=\"5B5B66\"/>" + Sz(0.8), qFormat: false);
        Style("Footer", "footer", "<w:jc w:val=\"center\"/>", "<w:color w:val=\"5B5B66\"/>" + Sz(0.8), qFormat: false);
        Style("FootnoteReference", "footnote reference", "", "<w:vertAlign w:val=\"superscript\"/>", type: "character", basedOn: null, qFormat: false);
        Style("Hyperlink", "Hyperlink", "", "<w:color w:val=\"1F4E9A\"/>", type: "character", basedOn: null, qFormat: false);
        Style("InlineCode", "Inline Code", "", "<w:rFonts w:ascii=\"Consolas\" w:hAnsi=\"Consolas\" w:cs=\"Consolas\"/>" + Sz(0.88) + "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F5F5F7\"/>",
            type: "character", basedOn: null);
        sb.Append("<w:style w:type=\"table\" w:styleId=\"SinewTable\"><w:name w:val=\"Sinew Table\"/><w:tblPr><w:tblCellMar><w:left w:w=\"113\" w:type=\"dxa\"/><w:right w:w=\"113\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>");
        return sb.Append("</w:styles>").ToString();
    }
}
