using System.Text;
using System.Text.RegularExpressions;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Reads the markup people write in reports and notebooks into document blocks: Markdown cells in full, and in
/// plain report text only what documents need, so ordinary text stays as written: <c>$x^2$</c> maths,
/// <c>@fig:rev</c> cross-references, <c>[@knuth84]</c> citations and <c>^[a footnote]</c>.
/// </summary>
public static partial class Markup
{
    /// <summary>The document with Markdown blocks parsed and plain text read for maths, references, citations and footnotes.</summary>
    public static List<DocBlock> Normalize(IEnumerable<DocBlock> blocks)
    {
        var result = new List<DocBlock>();
        foreach (var block in blocks)
        {
            switch (block)
            {
                case DocMarkdown markdown:
                    result.AddRange(Markdown(markdown.Markdown));
                    break;
                case DocParagraph paragraph:
                    result.Add(new DocParagraph(Plain(paragraph.Inlines)));
                    break;
                case DocSection section:
                    var (title, label) = TitleAndLabel(section.Title);
                    result.Add(section with { Title = title, Label = section.Label ?? label, Blocks = Normalize(section.Blocks) });
                    break;
                case DocList list:
                    result.Add(list with { Items = [.. list.Items.Select(i => (IReadOnlyList<DocBlock>)Normalize(i))] });
                    break;
                case DocQuote quote:
                    result.Add(new DocQuote(Normalize(quote.Blocks)));
                    break;
                case DocFigure figure:
                    result.Add(figure with
                    {
                        Body = Normalize([figure.Body]).FirstOrDefault() ?? figure.Body,
                        Caption = figure.Caption is null ? null : Plain(figure.Caption),
                    });
                    break;
                case DocRaw raw when OwnParts.IsOwn(raw):
                    result.Add(OwnParts.Read(raw));
                    break;
                default:
                    result.Add(block);
                    break;
            }
        }

        return result;
    }

    /// <summary>Plain text runs read for maths, references, citations and footnotes; the rest stays as it is.</summary>
    public static List<DocInline> Plain(IEnumerable<DocInline> inlines)
    {
        var result = new List<DocInline>();
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case DocText text:
                    result.AddRange(Inlines(text.Text, full: false));
                    break;
                case DocStrong strong:
                    result.Add(new DocStrong(Plain(strong.Inlines)));
                    break;
                case DocEmphasis emphasis:
                    result.Add(new DocEmphasis(Plain(emphasis.Inlines)));
                    break;
                case DocLink link:
                    result.Add(link with { Inlines = Plain(link.Inlines) });
                    break;
                default:
                    result.Add(inline);
                    break;
            }
        }

        return result;
    }

    /// <summary>A heading's text and the label written after it, as in <c>Method &lt;sec:method&gt;</c>.</summary>
    public static (string Title, string? Label) TitleAndLabel(string heading)
    {
        heading = heading.Trim();
        if (heading.EndsWith('>') && heading.LastIndexOf('<') is int open and > 0 && !heading[(open + 1)..^1].Contains(' '))
        {
            return (heading[..open].Trim(), heading[(open + 1)..^1]);
        }

        return (heading, null);
    }

    // ----- Markdown blocks -----

    /// <summary>
    /// Markdown as notebooks and reports use it: # headings (nested into sections), paragraphs, - and 1. lists,
    /// ``` code fences, &gt; quotes, $$ display maths $$ (with an optional &lt;label&gt; after), ---, and pipe tables.
    /// </summary>
    public static List<DocBlock> Markdown(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var flat = new List<(int Level, string? Heading, string? Label, DocBlock? Block)>();
        int i = 0;
        while (i < lines.Length)
        {
            string line = lines[i];
            string trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                i++;
                continue;
            }

            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                string fence = trimmed[..3];
                string language = trimmed[3..].Trim().Split(' ', 2)[0];
                var code = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].Trim().StartsWith(fence, StringComparison.Ordinal))
                {
                    code.Add(lines[i]);
                    i++;
                }

                i++;
                flat.Add((0, null, null, new DocCode(language.Length == 0 ? "text" : language, string.Join('\n', code))));
                continue;
            }

            if (trimmed.StartsWith("$$", StringComparison.Ordinal))
            {
                var math = new StringBuilder(trimmed[2..]);
                string? label = null;
                bool closed = math.ToString().Contains("$$", StringComparison.Ordinal);
                while (!closed && ++i < lines.Length)
                {
                    math.Append('\n').Append(lines[i]);
                    closed = lines[i].Contains("$$", StringComparison.Ordinal);
                }

                string text = math.ToString();
                int end = text.LastIndexOf("$$", StringComparison.Ordinal);
                string after = end >= 0 ? text[(end + 2)..].Trim() : "";
                if (after.StartsWith('<') && after.EndsWith('>'))
                {
                    label = after[1..^1];
                }

                flat.Add((0, null, null, new DocMath((end >= 0 ? text[..end] : text).Trim(), label)));
                i++;
                continue;
            }

            if (trimmed.StartsWith('#') && trimmed.TrimStart('#').StartsWith(' ') && trimmed.TakeWhile(c => c == '#').Count() <= 6)
            {
                int level = trimmed.TakeWhile(c => c == '#').Count();
                var (heading, label) = TitleAndLabel(trimmed[level..]);
                flat.Add((level, heading, label, null));
                i++;
                continue;
            }

            // a picture on a line of its own, whose text is its caption; one from the web stays a link
            if (PictureLine().Match(trimmed) is { Success: true } picture && !picture.Groups["file"].Value.Contains("://", StringComparison.Ordinal))
            {
                string words = picture.Groups["text"].Value.Trim(), file = picture.Groups["file"].Value;
                var caption = Inlines(words, full: true);
                var image = new DocImage(PictureFile.Read(Uri.UnescapeDataString(file), words.Length == 0 ? null : Text(caption)));
                string? label = picture.Groups["label"] is { Success: true } named ? named.Value : null;
                flat.Add((0, null, null, words.Length == 0 && label is null ? image : new DocFigure(image, words.Length == 0 ? null : caption, label)));
                i++;
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                i++;
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                var quoted = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith('>'))
                {
                    quoted.Add(lines[i].TrimStart()[1..].TrimStart());
                    i++;
                }

                flat.Add((0, null, null, new DocQuote(Markdown(string.Join('\n', quoted)))));
                continue;
            }

            if (IsListItem(trimmed, out bool ordered, out _))
            {
                var items = new List<IReadOnlyList<DocBlock>>();
                var current = new List<string>();
                int indent = lines[i].Length - lines[i].TrimStart().Length;
                while (i < lines.Length)
                {
                    // a list may itself be set in
                    string l = lines[i].Replace("\t", "    ", StringComparison.Ordinal);
                    l = l[Math.Min(indent, l.Length - l.TrimStart().Length)..];
                    if (l.Trim().Length == 0)
                    {
                        if (i + 1 < lines.Length && (lines[i + 1].StartsWith("  ", StringComparison.Ordinal) || IsListItem(lines[i + 1].Trim(), out _, out _)))
                        {
                            current.Add("");
                            i++;
                            continue;
                        }

                        break;
                    }

                    if (!l.StartsWith(' ') && IsListItem(l.Trim(), out bool o, out string rest) && o == ordered)
                    {
                        if (current.Count > 0)
                        {
                            items.Add(Markdown(Outdented(current)));
                        }

                        current = [rest];
                    }
                    else if (l.StartsWith(' '))
                    {
                        current.Add(l);
                    }
                    else if (current.Count > 0 && !IsListItem(l.Trim(), out _, out _))
                    {
                        current.Add(l.Trim()); // a lazy continuation of the item
                    }
                    else
                    {
                        break;
                    }

                    i++;
                }

                if (current.Count > 0)
                {
                    items.Add(Markdown(Outdented(current)));
                }

                flat.Add((0, null, null, new DocList(ordered, items)));
                continue;
            }

            if (trimmed.StartsWith('|') && i + 1 < lines.Length && IsTableRule(lines[i + 1]))
            {
                var header = Cells(trimmed);
                var aligns = Cells(lines[i + 1].Trim()).Select(c => c.StartsWith(':') && c.EndsWith(':') ? "center" : c.EndsWith(':') ? "right" : "left").ToList();
                i += 2;
                var rows = new List<DocRow>();
                while (i < lines.Length && lines[i].Trim().StartsWith('|'))
                {
                    var cells = Cells(lines[i].Trim());
                    rows.Add(new DocRow([.. Enumerable.Range(0, header.Count).Select(c => new DocCell(null, c < cells.Count ? cells[c] : ""))]));
                    i++;
                }

                var columns = header.Select((h, c) => new DocColumn(h, h, "text", Align: c < aligns.Count ? aligns[c] : "left")).ToList();
                flat.Add((0, null, null, new DocTable(columns, rows)));
                continue;
            }

            // a paragraph runs to the next blank line or block
            var paragraph = new List<string>();
            while (i < lines.Length && lines[i].Trim().Length > 0 && !StartsBlock(lines[i].Trim()))
            {
                paragraph.Add(lines[i].Trim());
                i++;
            }

            if (paragraph.Count == 0)
            {
                paragraph.Add(trimmed);
                i++;
            }

            flat.Add((0, null, null, new DocParagraph(Inlines(string.Join('\n', paragraph), full: true))));
        }

        return Nest(flat, 0, out _);
    }

    /// <summary>Headings become sections holding what follows them, up to the next heading at their level or above.</summary>
    private static List<DocBlock> Nest(List<(int Level, string? Heading, string? Label, DocBlock? Block)> flat, int start, out int end, int level = 0)
    {
        var blocks = new List<DocBlock>();
        int i = start;
        while (i < flat.Count)
        {
            var item = flat[i];
            if (item.Heading is not null)
            {
                if (item.Level <= level)
                {
                    break;
                }

                var inner = Nest(flat, i + 1, out int next, item.Level);
                blocks.Add(new DocSection(item.Heading, inner, item.Label));
                i = next;
                continue;
            }

            blocks.Add(item.Block!);
            i++;
        }

        end = i;
        return blocks;
    }

    private static bool StartsBlock(string line)
        => line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("$$", StringComparison.Ordinal) || line.StartsWith('>')
            || (line.StartsWith('#') && line.TrimStart('#').StartsWith(' ')) || IsListItem(line, out _, out _) || line.StartsWith('|') || PictureLine().IsMatch(line);

    [GeneratedRegex("""^!\[(?<text>.*)\]\(\s*<?(?<file>[^)>"]+?)>?(\s+"[^"]*")?\s*\)\s*(<(?<label>[\w:.\-]+)>)?$""")]
    private static partial Regex PictureLine();

    /// <summary>A list item's lines without the space its later lines are set in by, which may be two, three or four.</summary>
    private static string Outdented(List<string> lines)
    {
        static int Indent(string line) => line.Length - line.TrimStart().Length;
        int least = lines.Skip(1).Where(l => Indent(l) > 0 && l.Trim().Length > 0).Select(Indent).DefaultIfEmpty(0).Min();
        return string.Join('\n', lines.Select((l, i) => i == 0 ? l : l[Math.Min(least, Indent(l))..]));
    }

    private static bool IsListItem(string line, out bool ordered, out string rest)
    {
        ordered = false;
        rest = "";
        if (line.Length >= 2 && line[0] is '-' or '*' or '+' && line[1] == ' ')
        {
            rest = line[2..];
            return true;
        }

        int digits = line.TakeWhile(char.IsAsciiDigit).Count();
        if (digits > 0 && digits < 10 && line.Length > digits + 1 && line[digits] is '.' or ')' && line[digits + 1] == ' ')
        {
            ordered = true;
            rest = line[(digits + 2)..];
            return true;
        }

        return false;
    }

    private static bool IsTableRule(string line)
    {
        string t = line.Trim();
        return t.StartsWith('|') && t.Contains('-') && t.All(c => c is '|' or '-' or ':' or ' ');
    }

    private static List<string> Cells(string row)
    {
        string inner = row.Trim();
        if (inner.StartsWith('|'))
        {
            inner = inner[1..];
        }

        if (inner.EndsWith('|') && !inner.EndsWith("\\|", StringComparison.Ordinal))
        {
            inner = inner[..^1];
        }

        var cells = new List<string>();
        var cell = new StringBuilder();
        for (int i = 0; i < inner.Length; i++)
        {
            if (inner[i] == '\\' && i + 1 < inner.Length && inner[i + 1] == '|')
            {
                cell.Append('|');
                i++;
            }
            else if (inner[i] == '|')
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else
            {
                cell.Append(inner[i]);
            }
        }

        cells.Add(cell.ToString().Trim());
        return cells;
    }

    // ----- Inlines -----

    /// <summary>
    /// Inline markup. With <paramref name="full"/> (Markdown): **strong**, *emphasis*, `code`, [links](url) and line
    /// breaks too; always: $maths$, @label references, [@key] citations and ^[footnotes].
    /// </summary>
    public static List<DocInline> Inlines(string text, bool full)
    {
        var result = new List<DocInline>();
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length > 0)
            {
                result.Add(new DocText(plain.ToString()));
                plain.Clear();
            }
        }

        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length && "\\`*_[]()$@^#|".Contains(text[i + 1]))
            {
                plain.Append(text[i + 1]);
                i += 2;
                continue;
            }

            // in report text a $ before a digit is money, as in "$5"; in Markdown it can open maths, as in Pandoc
            if (c == '$' && (full || i + 1 >= text.Length || !char.IsAsciiDigit(text[i + 1])) && MathEnd(text, i) is int mathEnd)
            {
                Flush();
                result.Add(new DocInlineMath(text[(i + 1)..mathEnd]));
                i = mathEnd + 1;
                continue;
            }

            if (c == '^' && i + 1 < text.Length && text[i + 1] == '[' && Bracket(text, i + 1) is int noteEnd)
            {
                Flush();
                result.Add(new DocFootnote([new DocParagraph(Inlines(text[(i + 2)..noteEnd], full))]));
                i = noteEnd + 1;
                continue;
            }

            if (c == '[' && i + 1 < text.Length && text[i + 1] == '@' && Bracket(text, i) is int citeEnd)
            {
                Flush();
                foreach (string key in text[(i + 1)..citeEnd].Split(';', ','))
                {
                    string k = key.Trim().TrimStart('@').Trim();
                    if (k.Length > 0 && key.Trim().StartsWith('@'))
                    {
                        result.Add(new DocCite(k));
                    }
                }

                i = citeEnd + 1;
                continue;
            }

            if (c == '@' && (i == 0 || !char.IsLetterOrDigit(text[i - 1])) && i + 1 < text.Length && char.IsLetter(text[i + 1]))
            {
                int end = i + 1;
                while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is ':' or '_' or '-' or '.'))
                {
                    end++;
                }

                while (end > i + 1 && text[end - 1] is '.' or ':' or '-')
                {
                    end--; // a full stop after a reference ends the sentence
                }

                Flush();
                result.Add(new DocRef(text[(i + 1)..end]));
                i = end;
                continue;
            }

            if (full)
            {
                if (c == '`' && text.IndexOf('`', i + 1) is int codeEnd and > 0)
                {
                    Flush();
                    result.Add(new DocInlineCode(text[(i + 1)..codeEnd]));
                    i = codeEnd + 1;
                    continue;
                }

                if ((c == '*' || c == '_') && i + 1 < text.Length && text[i + 1] == c && Closing(text, i + 2, new string(c, 2)) is int strongEnd)
                {
                    Flush();
                    result.Add(new DocStrong(Inlines(text[(i + 2)..strongEnd], full)));
                    i = strongEnd + 2;
                    continue;
                }

                if ((c == '*' || (c == '_' && (i == 0 || !char.IsLetterOrDigit(text[i - 1])))) && i + 1 < text.Length && text[i + 1] != ' '
                    && Closing(text, i + 1, c.ToString()) is int emEnd && emEnd > i + 1)
                {
                    Flush();
                    result.Add(new DocEmphasis(Inlines(text[(i + 1)..emEnd], full)));
                    i = emEnd + 1;
                    continue;
                }

                if (c == '[' && Bracket(text, i) is int linkEnd && linkEnd + 1 < text.Length && text[linkEnd + 1] == '(' && text.IndexOf(')', linkEnd + 2) is int urlEnd and > 0)
                {
                    Flush();
                    result.Add(new DocLink(text[(linkEnd + 2)..urlEnd].Trim(), Inlines(text[(i + 1)..linkEnd], full)));
                    i = urlEnd + 1;
                    continue;
                }

                if (c == '\n')
                {
                    plain.Append(' ');
                    i++;
                    continue;
                }
            }

            plain.Append(c);
            i++;
        }

        Flush();
        return result;
    }

    /// <summary>
    /// The $ that closes inline maths opened at <paramref name="open"/>, as Pandoc reads it: the opening $ has no
    /// space after it, the closing one no space before it and no digit after it, so "$5 and $6" stays text.
    /// </summary>
    private static int? MathEnd(string text, int open)
    {
        if (open + 1 >= text.Length || char.IsWhiteSpace(text[open + 1]) || text[open + 1] == '$')
        {
            return null;
        }

        for (int i = open + 2; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
            }
            else if (text[i] == '$' && !char.IsWhiteSpace(text[i - 1]) && (i + 1 >= text.Length || !char.IsAsciiDigit(text[i + 1])))
            {
                return i;
            }
            else if (text[i] == '\n' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>Where <paramref name="close"/> next appears on the same paragraph, or null.</summary>
    private static int? Closing(string text, int from, string close)
    {
        int at = text.IndexOf(close, from, StringComparison.Ordinal);
        return at < 0 ? null : at;
    }

    /// <summary>The ] that closes the [ at <paramref name="open"/>, counting nested brackets, or null.</summary>
    private static int? Bracket(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] == '[')
            {
                depth++;
            }
            else if (text[i] == ']' && --depth == 0)
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>The text of inlines without their markup, for titles, alt text and bookmarks.</summary>
    public static string Text(IEnumerable<DocInline> inlines) => string.Concat(inlines.Select(i => i switch
    {
        DocText t => t.Text,
        DocStrong s => Text(s.Inlines),
        DocEmphasis e => Text(e.Inlines),
        DocInlineCode c => c.Code,
        DocLink l => Text(l.Inlines),
        DocInlineMath m => m.Math,
        DocRef r => r.Label,
        DocCite c => c.Key,
        DocCites c => string.Join(", ", c.Keys),
        _ => "",
    }));
}
