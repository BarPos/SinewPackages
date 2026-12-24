using System.Buffers.Binary;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Documents;

/// <summary>Picture files of the project that Markdown names: PNG, JPEG and SVG, with their sizes in pixels.</summary>
public static class PictureFile
{
    public static SinewPicture Read(string name, string? alt)
    {
        string file = Options.FindFile(name, ".");
        if (!File.Exists(file))
        {
            throw new SinewPluginException($"there is no picture {name}");
        }

        byte[] data = File.ReadAllBytes(file);
        var (mime, width, height) = data switch
        {
            [0x89, (byte)'P', (byte)'N', (byte)'G', ..] when data.Length > 24 => (SinewPicture.Png, BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20))),
            [0xFF, 0xD8, ..] when Jpeg(data) is { } size => ("image/jpeg", size.Width, size.Height),
            _ when Path.GetExtension(file).Equals(".svg", StringComparison.OrdinalIgnoreCase) && Svg(data) is { } size => (SinewPicture.Svg, size.Width, size.Height),
            _ => throw new SinewPluginException($"{name} is not a picture documents can hold: use .png, .jpg or .svg"),
        };
        return new SinewPicture(mime, data, width, height, alt);
    }

    /// <summary>The size in the frame header, after whatever segments come before it.</summary>
    private static (double Width, double Height)? Jpeg(byte[] data)
    {
        int at = 2;
        while (at + 9 < data.Length)
        {
            if (data[at] != 0xFF)
            {
                return null;
            }

            byte kind = data[at + 1];
            if (kind == 0xFF)
            {
                at++;
            }
            else if (kind is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                return (BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at + 7)), BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at + 5)));
            }
            else
            {
                at += 2 + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at + 2));
            }
        }

        return null;
    }

    private static (double Width, double Height)? Svg(byte[] data)
    {
        XElement? root;
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(data), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            root = XDocument.Load(reader).Root;
        }
        catch (XmlException)
        {
            return null;
        }

        if (root?.Name.LocalName != "svg")
        {
            return null;
        }

        double[] box = [.. ((string?)root.Attribute("viewBox") ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(Number)];
        double width = Length((string?)root.Attribute("width")), height = Length((string?)root.Attribute("height"));
        if (box is [_, _, > 0, > 0])
        {
            (width, height) = (width, height) switch
            {
                (0, 0) => (box[2], box[3]),
                (0, _) => (height * box[2] / box[3], height),
                (_, 0) => (width, width * box[3] / box[2]),
                _ => (width, height),
            };
        }

        return width > 0 && height > 0 ? (width, height) : (300, 150);
    }

    private static double Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : 0;

    /// <summary>An SVG length in pixels; 0 for none and for percentages, which depend on the page.</summary>
    private static double Length(string? text)
    {
        text = text?.Trim() ?? "";
        string number = text.TrimEnd([.. "abcdefghijklmnopqrstuvwxyz%"]);
        return Number(number) * text[number.Length..] switch { "" or "px" => 1, "pt" => 96 / 72.0, "pc" => 16, "mm" => 96 / 25.4, "cm" => 96 / 2.54, "in" => 96, "em" => 16, _ => 0 };
    }
}
