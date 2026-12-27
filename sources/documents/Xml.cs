using System.Globalization;
using System.Text;

namespace SinewPlugins.Documents;

/// <summary>The fixed parts of a .docx package: content types, relationships, styles, numbering and settings.</summary>
internal static class Xml
{
    private const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";

    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static string ContentTypes(bool header, bool footer, IEnumerable<(string Name, string Type)> more) => Head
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
        + string.Concat(more.Where(t => t.Name is not ("rels" or "xml" or "png" or "jpeg" or "svg")).Distinct().Select(t => t.Name.StartsWith('/')
            ? $"<Override PartName=\"{DocxWriter.X(t.Name)}\" ContentType=\"{t.Type}\"/>"
            : $"<Default Extension=\"{t.Name}\" ContentType=\"{t.Type}\"/>"))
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
        + " xmlns:m=\"" + Omml.Namespace + "\""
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

    /// <summary>The relationships of a part that has one.</summary>
    public static string Relationships(string id, string type, string target) => Head
        + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + $"<Relationship Id=\"{id}\" Type=\"{type}\" Target=\"{DocxWriter.X(target)}\"/></Relationships>";

    public static string Settings(string lang) => Head
        + "<w:settings xmlns:w=\"" + W + "\"><w:defaultTabStop w:val=\"720\"/><w:characterSpacingControl w:val=\"doNotCompress\"/>"
        + "<w:footnotePr><w:footnote w:id=\"-1\"/><w:footnote w:id=\"0\"/></w:footnotePr>"
        + "<w:compat><w:compatSetting w:name=\"compatibilityMode\" w:uri=\"http://schemas.microsoft.com/office/word\" w:val=\"15\"/></w:compat>"
        + $"<w:themeFontLang w:val=\"{Lang(lang)}\"/></w:settings>";

    /// <summary>The language with the region Word names it by.</summary>
    public static string Lang(string lang) => lang switch
    {
        "en" => "en-GB",
        "pl" => "pl-PL",
        "de" => "de-DE",
        "fr" => "fr-FR",
        "es" => "es-ES",
        _ => lang,
    };

    public static string Footnotes(IEnumerable<string> notes) => Head
        + "<w:footnotes xmlns:w=\"" + W + "\" xmlns:r=\"" + R + "\" xmlns:m=\"" + Omml.Namespace + "\">"
        + "<w:footnote w:type=\"separator\" w:id=\"-1\"><w:p><w:pPr><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr><w:r><w:separator/></w:r></w:p></w:footnote>"
        + "<w:footnote w:type=\"continuationSeparator\" w:id=\"0\"><w:p><w:pPr><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr><w:r><w:continuationSeparator/></w:r></w:p></w:footnote>"
        + string.Concat(notes) + "</w:footnotes>";

    public static string HeaderFooter(string tag, string text, bool pageNumber, string align, int width)
    {
        string runs = text.Length == 0 ? "" : $"<w:r><w:t xml:space=\"preserve\">{DocxWriter.X(text)}</w:t></w:r>";
        string page = "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> PAGE </w:instrText></w:r>"
            + "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>1</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";
        string content = pageNumber && text.Length > 0 ? runs + "<w:r><w:tab/></w:r>" + page : pageNumber ? page : runs;
        string tabs = pageNumber && text.Length > 0 ? "<w:tabs><w:tab w:val=\"right\" w:pos=\"" + width.ToString(CultureInfo.InvariantCulture) + "\"/></w:tabs>" : "";
        return Head + $"<w:{tag} xmlns:w=\"{W}\" xmlns:r=\"{R}\"><w:p><w:pPr><w:pStyle w:val=\"{(tag == "hdr" ? "Header" : "Footer")}\"/>{tabs}<w:jc w:val=\"{align}\"/></w:pPr>{content}</w:p></w:{tag}>";
    }

    public static string Numbering(IReadOnlyDictionary<int, bool> lists)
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
        foreach (var (id, ordered) in lists)
        {
            // every list is an instance of its own, so numbered lists start again from 1
            sb.Append(CultureInfo.InvariantCulture, $"<w:num w:numId=\"{id}\"><w:abstractNumId w:val=\"{(ordered ? 2 : 1)}\"/>")
                .Append(CultureInfo.InvariantCulture, $"{string.Concat(Enumerable.Range(0, 9).Select(l => $"<w:lvlOverride w:ilvl=\"{l}\"><w:startOverride w:val=\"1\"/></w:lvlOverride>"))}</w:num>");
        }

        return sb.Append("</w:numbering>").ToString();
    }

    public static string Styles(Options o)
    {
        string font = DocxWriter.X(StyleSheet.BodyFont(o));
        var sb = new StringBuilder(Head + "<w:styles xmlns:w=\"" + W + "\">");
        sb.Append($"<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"{font}\" w:hAnsi=\"{font}\" w:eastAsia=\"{font}\" w:cs=\"{font}\"/>")
            .Append($"<w:lang w:val=\"{Lang(o.Lang)}\"/></w:rPr></w:rPrDefault><w:pPrDefault/></w:docDefaults>");
        foreach (var style in StyleSheet.For(o))
        {
            sb.Append(style.Id == "Normal" ? "<w:style w:type=\"paragraph\" w:default=\"1\"" : style.Character ? "<w:style w:type=\"character\"" : "<w:style w:type=\"paragraph\"")
                .Append($" w:styleId=\"{style.Id}\"><w:name w:val=\"{style.Name}\"/>")
                .Append(style.BasedOn is null ? "" : $"<w:basedOn w:val=\"{style.BasedOn}\"/>")
                .Append(style.Next is null ? "" : $"<w:next w:val=\"{style.Next}\"/>")
                .Append(style.Listed ? "<w:qFormat/>" : "");
            string paragraph = ParagraphProperties(style), run = RunProperties(style);
            sb.Append(paragraph.Length > 0 ? $"<w:pPr>{paragraph}</w:pPr>" : "").Append(run.Length > 0 ? $"<w:rPr>{run}</w:rPr>" : "").Append("</w:style>");
        }

        sb.Append("<w:style w:type=\"table\" w:styleId=\"SinewTable\"><w:name w:val=\"Sinew Table\"/><w:tblPr><w:tblCellMar><w:left w:w=\"113\" w:type=\"dxa\"/><w:right w:w=\"113\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>");
        return sb.Append("</w:styles>").ToString();
    }

    // the order of the elements is the schema's, which Word holds files to
    private static string ParagraphProperties(StyleDef s)
    {
        if (s.Character)
        {
            return "";
        }

        var sb = new StringBuilder();
        sb.Append(s.KeepNext ? "<w:keepNext/>" : "").Append(s.Outline is not null ? "<w:keepLines/>" : "").Append(s.PageBreakBefore ? "<w:pageBreakBefore/>" : "");
        if (s.RuleLeft is not null || s.RuleTop is not null)
        {
            sb.Append("<w:pBdr>").Append(s.RuleTop is null ? "" : $"<w:top w:val=\"single\" w:sz=\"4\" w:space=\"4\" w:color=\"{s.RuleTop}\"/>")
                .Append(s.RuleLeft is null ? "" : $"<w:left w:val=\"single\" w:sz=\"18\" w:space=\"8\" w:color=\"{s.RuleLeft}\"/>").Append("</w:pBdr>");
        }

        sb.Append(s.Fill is null ? "" : $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{s.Fill}\"/>");
        sb.Append(s.Tab is null ? "" : $"<w:tabs><w:tab w:val=\"left\" w:pos=\"{s.Tab}\"/></w:tabs>");
        if (s.Before is not null || s.After is not null || s.Line is not null)
        {
            sb.Append("<w:spacing").Append(s.Before is null ? "" : $" w:before=\"{s.Before}\"").Append(s.After is null ? "" : $" w:after=\"{s.After}\"")
                .Append(s.Line is null ? "" : $" w:line=\"{s.Line}\" w:lineRule=\"{(s.LineExact ? "exact" : "auto")}\"").Append("/>");
        }

        if (s.Left is not null || s.Right is not null || s.Hanging is not null)
        {
            sb.Append("<w:ind").Append(s.Left is null ? "" : $" w:left=\"{s.Left}\"").Append(s.Right is null ? "" : $" w:right=\"{s.Right}\"")
                .Append(s.Hanging is null ? "" : $" w:hanging=\"{s.Hanging}\"").Append("/>");
        }

        return sb.Append(s.Id == "ListParagraph" ? "<w:contextualSpacing/>" : "").Append(s.Align is null ? "" : $"<w:jc w:val=\"{s.Align}\"/>")
            .Append(s.Outline is null ? "" : $"<w:outlineLvl w:val=\"{s.Outline}\"/>").ToString();
    }

    private static string RunProperties(StyleDef s)
        => (s.Mono ? $"<w:rFonts w:ascii=\"{StyleSheet.CodeFont}\" w:hAnsi=\"{StyleSheet.CodeFont}\" w:cs=\"{StyleSheet.CodeFont}\"/>" : "")
            + (s.Bold ? "<w:b/>" : "") + (s.Italic ? "<w:i/>" : "") + (s.Color is null ? "" : $"<w:color w:val=\"{s.Color}\"/>")
            + (s.Size is null ? "" : $"<w:sz w:val=\"{s.Size}\"/><w:szCs w:val=\"{s.Size}\"/>")
            + (s.Character && s.Fill is not null ? $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{s.Fill}\"/>" : "")
            + (s.Super ? "<w:vertAlign w:val=\"superscript\"/>" : "");
}
