using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using BarPos.Sinew.Sdk;
using SinewPlugins.Common;

namespace SinewPlugins.Spss;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "spss";

    public void Register(IPluginRegistry registry)
    {
        registry.AddReader(new SavReader());
        registry.AddFunction(new PluginFunction("labels", ["file"], args => SavReader.VariableLabels(Path.GetFullPath(args[0] as string
            ?? throw new SinewPluginException("labels needs a file name")))));
    }
}

/// <summary>
/// <c>read sav "survey.sav"</c>: SPSS system files, compressed or not, and .zsav files. Numbers are exact
/// numbers, DATE-like formats are dates and DATETIME formats date-times, and system-missing and user-missing
/// values are missing. A variable with value labels shows its labels as text, unless <c>with { labels: false }</c>.
/// </summary>
public sealed class SavReader : IReader
{
    public string Format => "sav";

    public SinewTable Read(string source, IReadOnlyDictionary<string, object?> options)
    {
        Cells.OnlyOptions(options, "sav", "labels", "encoding");
        bool labels = Cells.Option(options, "labels", true, "true or false");
        var file = SavFile.Load(source, options);
        var columns = new List<IReadOnlyList<object?>>();
        foreach (var variable in file.Variables)
        {
            IReadOnlyList<object?> values = variable.Values;
            if (labels && variable.Labels.Count > 0)
            {
                values = [.. values.Select(v => v is null ? null : variable.Labels.TryGetValue(Key(v), out string? label) ? label : Cells.Text(v))];
            }

            columns.Add(values);
        }

        return Cells.Table([.. file.Variables.Select(v => v.Name)], columns);
    }

    internal static string Key(object value) => value switch
    {
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
        _ => (value.ToString() ?? "").TrimEnd(),
    };

    /// <summary>A record of variable name → variable label, for the variables that have one.</summary>
    public static Dictionary<string, object?> VariableLabels(string path)
        => SavFile.Load(path, new Dictionary<string, object?>()).Variables
            .Where(v => v.Label.Length > 0)
            .ToDictionary(v => v.Name, v => (object?)v.Label, StringComparer.Ordinal);
}

internal sealed class SavVariable
{
    public string ShortName { get; set; } = "";

    public string Name { get; set; } = "";

    public string Label { get; set; } = "";

    /// <summary>0 for numbers, else the string width in bytes.</summary>
    public int Width { get; set; }

    /// <summary>Where the variable starts, in 8-byte slots of a case.</summary>
    public int Slot { get; set; }

    public int Slots => Width == 0 ? 1 : (Width + 7) / 8;

    public int FormatType { get; set; }

    public List<double> MissingValues { get; } = [];

    public (double Low, double High)? MissingRange { get; set; }

    public List<string> MissingStrings { get; } = [];

    public Dictionary<string, string> Labels { get; } = new(StringComparer.Ordinal);

    public List<object?> Values { get; } = [];

    /// <summary>For very long strings: the segment variables that follow this one.</summary>
    public List<SavVariable> Segments { get; } = [];
}

internal sealed class SavFile
{
    private static readonly DateTime SpssEpoch = new(1582, 10, 14);

    private readonly byte[] _bytes;
    private int _at;
    private bool _bigEndian;
    private Encoding _encoding = Encoding.UTF8;
    private double _sysmis = -double.MaxValue;

    private SavFile(byte[] bytes) => _bytes = bytes;

    public List<SavVariable> Variables { get; private set; } = [];

    public static SavFile Load(string path, IReadOnlyDictionary<string, object?> options)
    {
        if (!File.Exists(path))
        {
            throw new SinewPluginException($"file not found: {path}");
        }

        var file = new SavFile(File.ReadAllBytes(path));
        try
        {
            file.Read(options);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new SinewPluginException($"{Path.GetFileName(path)} ends early; the file may be cut off");
        }

        return file;
    }

    private void Read(IReadOnlyDictionary<string, object?> options)
    {
        string magic = _bytes.Length >= 4 ? Encoding.ASCII.GetString(_bytes, 0, 4) : "";
        if (magic is not ("$FL2" or "$FL3"))
        {
            throw new SinewPluginException(magic.StartsWith('$') ? "this SPSS file format is not supported" : "this is not an SPSS .sav file");
        }

        int layout = BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(64));
        _bigEndian = layout is not (2 or 3);
        _at = 68;
        I32(); // nominal case size
        int compression = I32();
        I32(); // weight index
        int cases = I32();
        double bias = F64();
        _at = 176;

        var all = new List<SavVariable>(); // every dictionary entry, continuations included
        var bySlot = new Dictionary<int, SavVariable>();
        int slot = 0;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var labelSets = new List<(List<(byte[] Raw, string Label)> Labels, List<int> Slots)>();
        var longNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var veryLong = new Dictionary<string, int>(StringComparer.Ordinal);
        var longStringLabels = new List<(string Name, List<(byte[] Raw, byte[] Label)>)>();
        var rawLabels = new List<(SavVariable Variable, byte[] Label)>();
        string? encodingName = null;
        int codePage = 0;
        while (true)
        {
            int type = I32();
            switch (type)
            {
                case 2:
                {
                    int width = I32();
                    bool hasLabel = I32() == 1;
                    int missing = I32();
                    int print = I32();
                    I32(); // write format
                    byte[] name = Take(8);
                    byte[]? label = null;
                    if (hasLabel)
                    {
                        int length = I32();
                        label = Take(length);
                        _at += (4 - length % 4) % 4;
                    }

                    var missingRaw = new List<byte[]>();
                    for (int i = 0; i < Math.Abs(missing); i++)
                    {
                        missingRaw.Add(Take(8));
                    }

                    if (width == -1)
                    {
                        slot++; // continuation of a long string
                        continue;
                    }

                    var variable = new SavVariable
                    {
                        ShortName = Encoding.ASCII.GetString(name).TrimEnd(' ', '\0'),
                        Width = width,
                        Slot = slot,
                        FormatType = (print >> 16) & 0xFF,
                    };
                    if (width == 0)
                    {
                        var doubles = missingRaw.Select(Double).ToList();
                        if (missing < 0 && doubles.Count >= 2)
                        {
                            variable.MissingRange = (doubles[0], doubles[1]);
                            variable.MissingValues.AddRange(doubles.Skip(2));
                        }
                        else
                        {
                            variable.MissingValues.AddRange(doubles);
                        }
                    }
                    else
                    {
                        variable.MissingStrings.AddRange(missingRaw.Select(r => Encoding.Latin1.GetString(r)));
                    }

                    if (label is not null)
                    {
                        rawLabels.Add((variable, label));
                    }

                    all.Add(variable);
                    bySlot[slot] = variable;
                    slot++;
                    break;
                }

                case 3:
                {
                    int count = I32();
                    var labels = new List<(byte[], string)>();
                    for (int i = 0; i < count; i++)
                    {
                        byte[] value = Take(8);
                        int length = _bytes[_at++];
                        byte[] text = Take(length);
                        _at += (8 - (length + 1) % 8) % 8;
                        labels.Add((value, Convert.ToBase64String(text)));
                    }

                    if (I32() != 4)
                    {
                        throw new SinewPluginException("the file's value labels are damaged");
                    }

                    int variables = I32();
                    var slots = new List<int>();
                    for (int i = 0; i < variables; i++)
                    {
                        slots.Add(I32() - 1);
                    }

                    labelSets.Add((labels, slots));
                    break;
                }

                case 6:
                    _at += I32() * 80;
                    break;

                case 7:
                {
                    int subtype = I32();
                    int size = I32();
                    int count = I32();
                    int start = _at;
                    int length = size * count;
                    switch (subtype)
                    {
                        case 3 when count >= 8:
                            _at = start + 7 * 4;
                            codePage = I32();
                            break;
                        case 4 when count >= 1:
                            _sysmis = F64();
                            break;
                        case 13:
                            foreach (string pair in Encoding.UTF8.GetString(_bytes, start, length).Split('\t', StringSplitOptions.RemoveEmptyEntries))
                            {
                                string[] kv = pair.Split('=', 2);
                                if (kv.Length == 2)
                                {
                                    longNames[kv[0]] = kv[1]; // decoded again below once the encoding is known
                                }
                            }

                            break;
                        case 14:
                            foreach (string pair in Encoding.ASCII.GetString(_bytes, start, length).Split(['\t', '\0'], StringSplitOptions.RemoveEmptyEntries))
                            {
                                string[] kv = pair.Split('=', 2);
                                if (kv.Length == 2 && int.TryParse(kv[1], NumberStyles.None, CultureInfo.InvariantCulture, out int w))
                                {
                                    veryLong[kv[0]] = w;
                                }
                            }

                            break;
                        case 20:
                            encodingName = Encoding.ASCII.GetString(_bytes, start, length).TrimEnd('\0');
                            break;
                        case 21:
                            longStringLabels.AddRange(LongStringLabels(start, length));
                            break;
                    }

                    _at = start + length;
                    break;
                }

                case 999:
                    I32();
                    goto Data;

                default:
                    throw new SinewPluginException($"the file has an unknown record type {type} at byte {_at - 4}");
            }
        }

    Data:
        _encoding = Cells.EncodingFrom(options, EncodingFor(encodingName, codePage));
        foreach (var (variable, label) in rawLabels)
        {
            variable.Label = _encoding.GetString(label).TrimEnd();
        }

        foreach (var variable in all)
        {
            variable.Name = longNames.TryGetValue(variable.ShortName, out string? longName) ? longName : variable.ShortName;
        }

        // very long strings: the variable named in subtype 14 is followed by segment variables
        var visible = new List<SavVariable>();
        for (int i = 0; i < all.Count; i++)
        {
            var variable = all[i];
            visible.Add(variable);
            if (veryLong.TryGetValue(variable.ShortName, out int fullWidth) && fullWidth > 255)
            {
                int segments = (fullWidth + 251) / 252;
                for (int s = 1; s < segments && i + 1 < all.Count; s++)
                {
                    variable.Segments.Add(all[++i]);
                }
            }
        }

        foreach (var (labels, slots) in labelSets)
        {
            foreach (int labelSlot in slots)
            {
                if (bySlot.TryGetValue(labelSlot, out var variable))
                {
                    foreach (var (raw, text) in labels)
                    {
                        string key = variable.Width == 0
                            ? SavReader.Key(Number(Double(raw), variable) ?? (object)"")
                            : _encoding.GetString(raw).TrimEnd();
                        variable.Labels[key] = _encoding.GetString(Convert.FromBase64String(text));
                    }
                }
            }
        }

        foreach (var (name, labels) in longStringLabels)
        {
            var variable = visible.FirstOrDefault(v => v.Name == name || v.ShortName == name);
            foreach (var (raw, label) in labels)
            {
                variable?.Labels.TryAdd(_encoding.GetString(raw).TrimEnd(), _encoding.GetString(label));
            }
        }

        Variables = visible;
        byte[] data = _bytes;
        int dataStart = _at;
        if (Encoding.ASCII.GetString(_bytes, 0, 4) == "$FL3")
        {
            data = Inflate(dataStart);
            dataStart = 0;
            compression = 1;
        }

        ReadCases(data, dataStart, compression, bias, slot, cases);
    }

    private List<(string, List<(byte[], byte[])>)> LongStringLabels(int start, int length)
    {
        var result = new List<(string, List<(byte[], byte[])>)>();
        int saved = _at;
        _at = start;
        while (_at < start + length)
        {
            string name = Encoding.UTF8.GetString(Take(I32()));
            I32(); // width
            int count = I32();
            var labels = new List<(byte[], byte[])>();
            for (int i = 0; i < count; i++)
            {
                byte[] value = Take(I32());
                byte[] label = Take(I32());
                labels.Add((value, label));
            }

            result.Add((name, labels));
        }

        _at = saved;
        return result;
    }

    private static Encoding EncodingFor(string? name, int codePage)
    {
        try
        {
            if (!string.IsNullOrEmpty(name))
            {
                return Encoding.GetEncoding(name);
            }

            if (codePage is > 2 and not 65001)
            {
                return Encoding.GetEncoding(codePage);
            }
        }
        catch (ArgumentException)
        {
        }
        catch (NotSupportedException)
        {
        }

        return codePage == 2 ? Encoding.GetEncoding(1252) : Encoding.UTF8;
    }

    /// <summary>A .zsav file: the data is a series of zlib blocks after a small header.</summary>
    private byte[] Inflate(int headerAt)
    {
        long trailer = I64At(headerAt + 8);
        int blocks = I32At((int)trailer + 20);
        using var output = new MemoryStream();
        for (int b = 0; b < blocks; b++)
        {
            int entry = (int)trailer + 24 + b * 24;
            long compressedAt = I64At(entry + 8);
            int compressedSize = I32At(entry + 20);
            using var zlib = new ZLibStream(new MemoryStream(_bytes, (int)compressedAt, compressedSize), CompressionMode.Decompress);
            zlib.CopyTo(output);
        }

        return output.ToArray();
    }

    private void ReadCases(byte[] data, int start, int compression, double bias, int slotsPerCase, int cases)
    {
        var slots = new List<byte[]>();
        int at = start;
        byte[] commands = [];
        int command = 8;
        bool done = false;

        // returns the next 8-byte slot, or null at the end of the data
        byte[]? Next()
        {
            if (compression == 0)
            {
                if (at + 8 > data.Length)
                {
                    return null;
                }

                byte[] raw = data[at..(at + 8)];
                at += 8;
                return raw;
            }

            while (!done)
            {
                if (command == 8)
                {
                    if (at + 8 > data.Length)
                    {
                        return null;
                    }

                    commands = data[at..(at + 8)];
                    at += 8;
                    command = 0;
                }

                byte code = commands[command++];
                switch (code)
                {
                    case 0:
                        continue;
                    case 252:
                        done = true;
                        return null;
                    case 253:
                    {
                        if (at + 8 > data.Length)
                        {
                            return null;
                        }

                        byte[] raw = data[at..(at + 8)];
                        at += 8;
                        return raw;
                    }

                    case 254:
                        return "        "u8.ToArray();
                    case 255:
                        return DoubleBytes(_sysmis);
                    default:
                        return DoubleBytes(code - bias);
                }
            }

            return null;
        }

        for (int c = 0; cases < 0 || c < cases; c++)
        {
            slots.Clear();
            for (int s = 0; s < slotsPerCase; s++)
            {
                byte[]? raw = Next();
                if (raw is null)
                {
                    if (s == 0)
                    {
                        return;
                    }

                    throw new SinewPluginException("the data ends in the middle of a case; the file may be cut off");
                }

                slots.Add(raw);
            }

            foreach (var variable in Variables)
            {
                variable.Values.Add(Value(variable, slots));
            }
        }
    }

    private object? Value(SavVariable variable, List<byte[]> slots)
    {
        if (variable.Width == 0)
        {
            double d = Double(slots[variable.Slot]);
            if (d == _sysmis || double.IsNaN(d) || variable.MissingValues.Contains(d) ||
                variable.MissingRange is var (low, high) && d >= low && d <= high)
            {
                return null;
            }

            return Number(d, variable);
        }

        var bytes = new List<byte>();
        foreach (var part in variable.Segments.Count == 0 ? [variable] : variable.Segments.Prepend(variable))
        {
            int used = variable.Segments.Count == 0 ? part.Width : Math.Min(part.Width, 252);
            for (int s = 0; s < part.Slots && bytes.Count < int.MaxValue; s++)
            {
                byte[] slot = slots[part.Slot + s];
                int take = Math.Min(8, used - s * 8);
                if (take <= 0)
                {
                    break;
                }

                bytes.AddRange(slot.AsSpan(0, take).ToArray());
            }
        }

        string text = _encoding.GetString([.. bytes]).TrimEnd(' ', '\0');
        if (text.Length == 0 || variable.MissingStrings.Any(m => m.TrimEnd() == text))
        {
            return null;
        }

        return text;
    }

    private static object? Number(double d, SavVariable variable)
    {
        switch (variable.FormatType)
        {
            case 20 or 23 or 24 or 28 or 29 or 30 or 38 or 39:
                return Math.Abs(d) < 1e12 ? DateOnly.FromDateTime(SpssEpoch.AddSeconds(d)) : null;
            case 22 or 41:
                return Math.Abs(d) < 1e12 ? SpssEpoch.AddSeconds(Math.Round(d, 3)) : null;
        }

        if (!double.IsFinite(d) || Math.Abs(d) > 7.9e27)
        {
            return null;
        }

        decimal value = (decimal)d;
        return value;
    }

    private double Double(byte[] raw)
        => _bigEndian ? BinaryPrimitives.ReadDoubleBigEndian(raw) : BinaryPrimitives.ReadDoubleLittleEndian(raw);

    private byte[] DoubleBytes(double d)
    {
        byte[] raw = new byte[8];
        if (_bigEndian)
        {
            BinaryPrimitives.WriteDoubleBigEndian(raw, d);
        }
        else
        {
            BinaryPrimitives.WriteDoubleLittleEndian(raw, d);
        }

        return raw;
    }

    private byte[] Take(int length)
    {
        byte[] raw = _bytes[_at..(_at + length)];
        _at += length;
        return raw;
    }

    private int I32()
    {
        int value = I32At(_at);
        _at += 4;
        return value;
    }

    private int I32At(int at)
        => _bigEndian ? BinaryPrimitives.ReadInt32BigEndian(_bytes.AsSpan(at)) : BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(at));

    private long I64At(int at)
        => _bigEndian ? BinaryPrimitives.ReadInt64BigEndian(_bytes.AsSpan(at)) : BinaryPrimitives.ReadInt64LittleEndian(_bytes.AsSpan(at));

    private double F64()
    {
        double value = _bigEndian ? BinaryPrimitives.ReadDoubleBigEndian(_bytes.AsSpan(_at)) : BinaryPrimitives.ReadDoubleLittleEndian(_bytes.AsSpan(_at));
        _at += 8;
        return value;
    }
}
