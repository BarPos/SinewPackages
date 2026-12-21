using System.Diagnostics;
using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>
/// Runs Typst: the copy that comes with this plugin (next to its program), or the one named by the
/// <c>typst:</c> option or the SINEW_TYPST environment variable, or a <c>typst</c> on the PATH.
/// </summary>
public static class Typst
{
    /// <summary>Pixels per inch of the PNG pictures Typst draws.</summary>
    public const int Ppi = 220;

    private static string ProgramName => OperatingSystem.IsWindows() ? "typst.exe" : "typst";

    /// <summary>The Typst program to run, or null when there is none.</summary>
    public static string? Find(Options? options = null)
    {
        foreach (string? candidate in new[]
        {
            options?.Typst,
            Environment.GetEnvironmentVariable("SINEW_TYPST"),
            Path.Combine(AppContext.BaseDirectory, ProgramName),
            Path.Combine(AppContext.BaseDirectory, "typst", ProgramName),
        })
        {
            if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
            {
                MakeExecutable(candidate);
                return candidate;
            }
        }

        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(folder, ProgramName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Archives do not always keep the executable bit of the bundled Typst; give it back.</summary>
    private static void MakeExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var mode = File.GetUnixFileMode(path);
            if (!mode.HasFlag(UnixFileMode.UserExecute))
            {
                File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static string Require(Options? options)
        => Find(options) ?? throw new SinewPluginException(
            "this needs Typst, which comes with the documents plugin but was not found next to it; "
            + "reinstall the plugin with: sinew add documents (or set SINEW_TYPST to a typst program)");

    /// <summary>Typesets the document as a PDF at <paramref name="path"/>.</summary>
    public static void Pdf(Prepared doc, string path)
    {
        string typst = Require(doc.Options);
        string folder = TempFolder();
        try
        {
            var (markup, images) = TypstWriter.Write(doc);
            File.WriteAllText(Path.Combine(folder, "main.typ"), markup);
            foreach (var (name, data) in images)
            {
                File.WriteAllBytes(Path.Combine(folder, name), data);
            }

            if (doc.Options.Bibliography is { } bib)
            {
                File.Copy(bib, Path.Combine(folder, TypstWriter.BibFile));
            }

            string output = Path.Combine(folder, "out.pdf");
            Run(typst, folder, ["compile", "--root", folder, "--diagnostic-format", "short", .. FontArgs(), "main.typ", output], markup);
            File.Copy(output, path, overwrite: true);
        }
        finally
        {
            TryDelete(folder);
        }
    }

    /// <summary>
    /// Typesets each piece of Typst markup on a page of its own size and returns the pages as SVG or PNG:
    /// how maths reaches HTML and Word, and how SVG pictures become PNG for Word. Null when there is no Typst.
    /// </summary>
    public static List<byte[]>? Pieces(IReadOnlyList<string> pieces, string format, Options options, double size, IReadOnlyList<(string Name, byte[] Data)>? files = null)
    {
        if (pieces.Count == 0)
        {
            return [];
        }

        if (Find(options) is not { } typst)
        {
            return null;
        }

        string folder = TempFolder();
        try
        {
            var sb = new StringBuilder();
            sb.Append("#set page(width: auto, height: auto, margin: 0.5pt, fill: none)\n");
            sb.Append($"#set text(font: \"New Computer Modern\", size: {size.ToString(System.Globalization.CultureInfo.InvariantCulture)}pt, lang: \"{options.Lang}\", top-edge: \"bounds\", bottom-edge: \"bounds\")\n");
            for (int i = 0; i < pieces.Count; i++)
            {
                sb.Append(i == 0 ? "" : "#pagebreak()\n").Append(pieces[i]).Append('\n');
            }

            File.WriteAllText(Path.Combine(folder, "pieces.typ"), sb.ToString());
            foreach (var (name, data) in files ?? [])
            {
                File.WriteAllBytes(Path.Combine(folder, name), data);
            }

            var args = new List<string> { "compile", "--root", folder, "--diagnostic-format", "short", "--format", format };
            if (format == "png")
            {
                args.AddRange(["--ppi", Ppi.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
            }

            args.AddRange(FontArgs());
            args.AddRange(["pieces.typ", Path.Combine(folder, "piece-{0p}." + format)]);
            Run(typst, folder, args, sb.ToString());
            var files2 = Directory.GetFiles(folder, "piece-*." + format).Order(StringComparer.Ordinal).ToList();
            if (files2.Count != pieces.Count)
            {
                throw new SinewPluginException($"Typst made {files2.Count} pictures for {pieces.Count} pieces");
            }

            return [.. files2.Select(File.ReadAllBytes)];
        }
        finally
        {
            TryDelete(folder);
        }
    }

    private static IEnumerable<string> FontArgs()
    {
        // fonts that come with the plugin, if any, then the computer's own
        string fonts = Path.Combine(AppContext.BaseDirectory, "fonts");
        return Directory.Exists(fonts) ? ["--font-path", fonts] : [];
    }

    private static void Run(string typst, string folder, IReadOnlyList<string> args, string source)
    {
        var start = new ProcessStartInfo(typst)
        {
            WorkingDirectory = folder,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        // Typst would otherwise look for packages online; documents use none
        start.Environment["TYPST_PACKAGE_CACHE_PATH"] = Path.Combine(folder, ".packages");
        start.Environment["NO_COLOR"] = "1";
        using var process = Process.Start(start) ?? throw new SinewPluginException($"could not start {typst}");
        var stderr = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill(entireProcessTree: true);
            throw new SinewPluginException("Typst took more than three minutes and was stopped");
        }

        if (process.ExitCode != 0)
        {
            throw new SinewPluginException(Explain(stderr.Result, source));
        }
    }

    /// <summary>Typst's first error, with the line of markup it points at so maths mistakes can be found.</summary>
    public static string Explain(string stderr, string source)
    {
        var lines = source.Split('\n');
        foreach (string line in stderr.Split('\n'))
        {
            // short diagnostics read: main.typ:12:5: error: unknown variable: foo
            int at = line.IndexOf(": error: ", StringComparison.Ordinal);
            if (at < 0)
            {
                continue;
            }

            string message = line[(at + 9)..].Trim();
            var place = line[..at].Split(':');
            string context = "";
            if (place.Length >= 2 && int.TryParse(place[^2], out int number) && number >= 1 && number <= lines.Length)
            {
                string text = lines[number - 1].Trim();
                context = $" in: {(text.Length > 120 ? text[..120] + "…" : text)}";
            }

            return $"Typst could not typeset the document: {message}{context}";
        }

        string first = stderr.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "no message";
        return "Typst could not typeset the document: " + first;
    }

    private static string TempFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sinew-documents-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
