using System.Buffers.Binary;
using System.Text;

namespace SinewPlugins.Documents;

/// <summary>A font file in a project's fonts folder, read just enough to know its family and style.</summary>
public sealed record FontFile(string Path, string Family, bool Bold, bool Italic)
{
    /// <summary>The TrueType and OpenType fonts under a folder.</summary>
    public static IEnumerable<FontFile> In(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Where(f => System.IO.Path.GetExtension(f).ToLowerInvariant() is ".ttf" or ".otf").Order(StringComparer.Ordinal)
        .Select(Read).OfType<FontFile>();

    /// <summary>The family and style from the font's name table, or null when the file is not a font.</summary>
    public static FontFile? Read(string path)
    {
        try
        {
            byte[] data = File.ReadAllBytes(path);
            int tables = U16(data, 4);
            int name = 0;
            for (int i = 0; i < tables; i++)
            {
                int record = 12 + i * 16;
                if (Encoding.ASCII.GetString(data, record, 4) == "name")
                {
                    name = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(record + 8));
                }
            }

            if (name == 0)
            {
                return null;
            }

            var names = new Dictionary<int, string>();
            int count = U16(data, name + 2), strings = name + U16(data, name + 4);
            for (int i = 0; i < count; i++)
            {
                int record = name + 6 + i * 12;
                int platform = U16(data, record), language = U16(data, record + 4), id = U16(data, record + 6);
                // Windows names in English, which every font has
                if (platform == 3 && language == 0x409 && id is (1 or 2 or 16 or 17))
                {
                    names[id] = Encoding.BigEndianUnicode.GetString(data, strings + U16(data, record + 10), U16(data, record + 8));
                }
            }

            string style = names.GetValueOrDefault(17) ?? names.GetValueOrDefault(2) ?? "";
            return (names.GetValueOrDefault(16) ?? names.GetValueOrDefault(1)) is { } family
                ? new FontFile(path, family, style.Contains("Bold", StringComparison.OrdinalIgnoreCase),
                    style.Contains("Italic", StringComparison.OrdinalIgnoreCase) || style.Contains("Oblique", StringComparison.OrdinalIgnoreCase))
                : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or IOException)
        {
            return null;
        }
    }

    private static int U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));
}
