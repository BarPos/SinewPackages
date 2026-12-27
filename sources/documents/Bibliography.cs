using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>The entries of BibTeX and Hayagriva files, read for their keys only: Typst formats citations for every format.</summary>
public static class Bibliography
{
    /// <summary>The keys in the files, to check citations before anything is written.</summary>
    public static IReadOnlySet<string> Keys(IEnumerable<string> files)
        => files.SelectMany(f => f.EndsWith(".bib", StringComparison.OrdinalIgnoreCase) ? BibTeX(File.ReadAllText(f)) : Hayagriva(File.ReadLines(f))).ToHashSet(StringComparer.Ordinal);

    /// <summary>The keys of a BibTeX file; @string, @comment and @preamble have none.</summary>
    public static IEnumerable<string> BibTeX(string text)
    {
        int i = 0;
        while ((i = text.IndexOf('@', i)) >= 0)
        {
            int open = text.IndexOfAny(['{', '('], i);
            if (open < 0)
            {
                yield break;
            }

            string type = text[(i + 1)..open].Trim().ToLowerInvariant();
            int close = Matching(text, open);
            int comma = text.IndexOf(',', open, close - open);
            i = close + 1;
            if (comma > 0 && type is not ("string" or "comment" or "preamble") && type.Length > 0 && type.All(char.IsAsciiLetter))
            {
                yield return text[(open + 1)..comma].Trim();
            }
        }
    }

    /// <summary>The keys of a Hayagriva file: the names at the start of a line.</summary>
    public static IEnumerable<string> Hayagriva(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && !char.IsWhiteSpace(line[0]) && line[0] is not ('#' or '-'))
            {
                yield return line[..colon].Trim().Trim('"', '\'');
            }
        }
    }

    private static int Matching(string text, int open)
    {
        char o = text[open], c = o == '{' ? '}' : ')';
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
            }
            else if (text[i] == o)
            {
                depth++;
            }
            else if (text[i] == c && --depth == 0)
            {
                return i;
            }
        }

        return text.Length - 1;
    }
}
