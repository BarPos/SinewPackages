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

    /// <summary>What to do without a Typst, after the word for what needs it.</summary>
    public const string Missing = "need Typst, which comes with the documents plugin but was not found next to it; "
        + "reinstall the plugin with: sinew add documents (or set SINEW_TYPST to a typst program)";

    private static string Require(Options? options) => Find(options) ?? throw new SinewPluginException("PDF files " + Missing);

    /// <summary>Typesets the document as a PDF at <paramref name="path"/>.</summary>
    public static void Pdf(Prepared doc, string path)
    {
        string typst = Require(doc.Options);

        // the project's template may name files next to it, which Typst reads only from the folder it is given
        string? template = doc.Options.TemplateFiles.GetValueOrDefault(".typ");
        string root = template is null ? "" : Path.GetDirectoryName(template)!;
        string folder = TempFolder(template is null ? null : root);
        try
        {
            var (markup, files) = TypstWriter.Write(doc, template: template is null ? null : "../" + Path.GetFileName(template));
            File.WriteAllText(Path.Combine(folder, "main.typ"), markup);
            foreach (var (name, data) in files)
            {
                File.WriteAllBytes(Path.Combine(folder, name), data);
            }

            string output = Path.Combine(folder, "out.pdf");
            var args = new List<string> { "compile", "--root", template is null ? folder : root, "--diagnostic-format", "short" };
            if (doc.Options.PdfStandard is { } standard)
            {
                args.AddRange(["--pdf-standard", standard]);
            }

            Run(typst, folder, [.. args, .. FontArgs(doc.Options), "main.typ", output], markup);
            File.Copy(output, path, overwrite: true);
        }
        finally
        {
            TryDelete(folder);
        }
    }

    /// <summary>A Typst file of the project typeset as a PDF, with <paramref name="data"/> in the file sys.inputs.data names.</summary>
    public static void Template(string template, byte[] data, string path, string? program)
    {
        string typst = program is not null && File.Exists(program) ? program : Require(null);
        string folder = Path.GetDirectoryName(Path.GetFullPath(template))!;

        // the data goes next to the template, where Typst lets it be read, under a name of its own
        string dataFile = Path.Combine(folder, $".sinew-{Guid.NewGuid().ToString("N")[..12]}.json");
        try
        {
            File.WriteAllBytes(dataFile, data);
            Run(typst, folder, ["compile", "--root", folder, "--diagnostic-format", "short", "--input", "data=" + Path.GetFileName(dataFile),
                .. FontArgs(null), Path.GetFileName(template), Path.GetFullPath(path)], File.ReadAllText(template));
        }
        finally
        {
            File.Delete(dataFile);
        }
    }

    /// <summary>Typst markup as HTML, and what Typst warned about, by line.</summary>
    public static (string Html, List<(int Line, string Message)> Warnings) Html(string markup, Options options)
    {
        string typst = Require(options);
        string folder = TempFolder();
        try
        {
            File.WriteAllText(Path.Combine(folder, "main.typ"), markup);
            foreach (var (name, data) in TypstWriter.SharedFiles(options))
            {
                File.WriteAllBytes(Path.Combine(folder, name), data);
            }

            string output = Path.Combine(folder, "out.html");
            string messages = Run(typst, folder, ["compile", "--root", folder, "--features", "html", "--format", "html", "--diagnostic-format", "short",
                .. FontArgs(options), "main.typ", output], markup);
            var warnings = new List<(int, string)>();
            foreach (string line in messages.Split('\n'))
            {
                int at = line.IndexOf(": warning: ", StringComparison.Ordinal);
                string[] place = at < 0 ? [] : line[..at].Split(':');
                if (place.Length >= 2 && int.TryParse(place[^2], out int number))
                {
                    warnings.Add((number, line[(at + ": warning: ".Length)..]));
                }
            }

            return (File.ReadAllText(output), warnings);
        }
        finally
        {
            TryDelete(folder);
        }
    }

    /// <summary>
    /// Typesets each piece of Typst markup on a page of its own size and returns the pages as SVG or PNG:
    /// how maths reaches formats without maths of their own, and how SVG pictures become PNG for Word. With pdf,
    /// one file with a page for each piece. Null when there is no Typst.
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

            args.AddRange(FontArgs(options));
            if (format == "pdf")
            {
                string whole = Path.Combine(folder, "pieces.pdf");
                Run(typst, folder, [.. args, "pieces.typ", whole], sb.ToString());
                return [File.ReadAllBytes(whole)];
            }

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

    private static List<string> FontArgs(Options? options)
    {
        // the project's fonts, then those that come with the plugin; Typst adds its own and the computer's
        List<string> folders = [.. options?.Fonts ?? [], Path.Combine(AppContext.BaseDirectory, "fonts")];
        return [.. folders.Where(Directory.Exists).SelectMany(f => new[] { "--font-path", f })];
    }

    /// <summary>Runs Typst and returns what it wrote to standard error, or fails with its first error.</summary>
    private static string Run(string typst, string folder, IReadOnlyList<string> args, string source)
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

        return stderr.Result;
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

    private static string TempFolder(string? inside = null)
    {
        string folder = Path.Combine(inside ?? Path.GetTempPath(), (inside is null ? "" : ".") + "sinew-documents-" + Guid.NewGuid().ToString("N")[..12]);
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
