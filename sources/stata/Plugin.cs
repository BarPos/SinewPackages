using System.Buffers.Binary;
using System.Text;
using BarPos.Sinew.Sdk;
using SinewPlugins.Common;

namespace SinewPlugins.Stata;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "stata";

    public void Register(IPluginRegistry registry)
    {
        registry.AddReader(new DtaReader());
        registry.AddFunction(new PluginFunction("labels", ["file"], args => DtaReader.VariableLabels(Path.GetFullPath(args[0] as string
            ?? throw new SinewPluginException("labels needs a file name")))));
    }
}

/// <summary>
/// <c>read dta "survey.dta"</c>: Stata data files from Stata 8 to 18 (formats 113 to 119). Numbers are exact
/// numbers (float and double variables are floats), %td dates are dates and %tc times are date-times, and
/// Stata's missing values (., .a to .z) are missing. A variable with value labels shows its labels as text,
/// unless <c>with { labels: false }</c>.
/// </summary>
public sealed class DtaReader : IReader
{
    public string Format => "dta";

    public SinewTable Read(string source, IReadOnlyDictionary<string, object?> options)
    {
        Cells.OnlyOptions(options, "dta", "labels", "encoding");
        bool labels = Cells.Option(options, "labels", true, "true or false");
        var file = DtaFile.Load(source, options);
        var names = new List<string>();
        var columns = new List<IReadOnlyList<object?>>();
        for (int v = 0; v < file.Names.Count; v++)
        {
            names.Add(file.Names[v]);
            var values = file.Columns[v];
            if (labels && file.LabelSets[v] is { Length: > 0 } set && file.ValueLabels.TryGetValue(set, out var table))
            {
                values = [.. values.Select(x => x is decimal d && d == Math.Floor(d) && d is >= int.MinValue and <= int.MaxValue && table.TryGetValue((int)d, out string? label)
                    ? label
                    : x is null ? null : Cells.Text(x))];
            }

            columns.Add(values);
        }

        return Cells.Table(names, columns);
    }

    /// <summary>A record of variable name → variable label, for the variables that have one.</summary>
    public static Dictionary<string, object?> VariableLabels(string path)
    {
        var file = DtaFile.Load(path, new Dictionary<string, object?>());
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (int v = 0; v < file.Names.Count; v++)
        {
            if (file.VariableLabels[v].Length > 0)
            {
                result[file.Names[v]] = file.VariableLabels[v];
            }
        }

        return result;
    }
}

/// <summary>A .dta file read into memory.</summary>
internal sealed class DtaFile
{
    public List<string> Names { get; } = [];

    public List<string> VariableLabels { get; } = [];

    public List<string> LabelSets { get; } = [];

    public List<object?[]> Columns { get; } = [];

    public Dictionary<string, Dictionary<int, string>> ValueLabels { get; } = new(StringComparer.Ordinal);

    private readonly byte[] _bytes;
    private int _at;
    private bool _bigEndian;
    private int _release;
    private Encoding _text = Encoding.UTF8;

    private DtaFile(byte[] bytes) => _bytes = bytes;

    public static DtaFile Load(string path, IReadOnlyDictionary<string, object?> options)
    {
        if (!File.Exists(path))
        {
            throw new SinewPluginException($"file not found: {path}");
        }

        var file = new DtaFile(File.ReadAllBytes(path));
        try
        {
            if (file._bytes.Length > 11 && Encoding.ASCII.GetString(file._bytes, 0, 11) == "<stata_dta>")
            {
                file.ReadTagged(options);
            }
            else
            {
                file.ReadOld(options);
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new SinewPluginException($"{Path.GetFileName(path)} ends early; the file may be cut off");
        }

        return file;
    }

    // ---- formats 117, 118, 119 ----

    private void ReadTagged(IReadOnlyDictionary<string, object?> options)
    {
        Expect("<stata_dta><header><release>");
        _release = int.Parse(Encoding.ASCII.GetString(_bytes, _at, 3), System.Globalization.CultureInfo.InvariantCulture);
        _at += 3;
        if (_release is < 117 or > 119)
        {
            throw new SinewPluginException($"Stata format {_release} is not supported; this reader knows 113 to 119");
        }

        Expect("</release><byteorder>");
        _bigEndian = Encoding.ASCII.GetString(_bytes, _at, 3) == "MSF";
        _at += 3;
        _text = _release >= 118 ? Encoding.UTF8 : Latin(options);
        Expect("</byteorder><K>");
        int variables = _release == 119 ? (int)U32() : U16();
        Expect("</K><N>");
        long rows = _release == 117 ? U32() : (long)U64();
        Expect("</N><label>");
        int labelLength = _release == 117 ? _bytes[_at++] : U16();
        _at += labelLength;
        Expect("</label><timestamp>");
        _at += _bytes[_at] + 1;
        Expect("</timestamp></header><map>");
        var map = new long[14];
        for (int i = 0; i < 14; i++)
        {
            map[i] = (long)U64();
        }

        int nameLength = _release == 117 ? 33 : 129;
        _at = (int)map[2];
        Expect("<variable_types>");
        var types = new int[variables];
        for (int v = 0; v < variables; v++)
        {
            types[v] = U16();
        }

        _at = (int)map[3];
        Expect("<varnames>");
        for (int v = 0; v < variables; v++)
        {
            Names.Add(Fixed(nameLength));
        }

        _at = (int)map[5];
        Expect("<formats>");
        var formats = new string[variables];
        for (int v = 0; v < variables; v++)
        {
            formats[v] = Fixed(_release == 117 ? 49 : 57);
        }

        _at = (int)map[6];
        Expect("<value_label_names>");
        for (int v = 0; v < variables; v++)
        {
            LabelSets.Add(Fixed(nameLength));
        }

        _at = (int)map[7];
        Expect("<variable_labels>");
        for (int v = 0; v < variables; v++)
        {
            VariableLabels.Add(Fixed(_release == 117 ? 81 : 321));
        }

        // strL values live after the data; read them first so the data can refer to them
        var strls = new Dictionary<(long, long), string>();
        _at = (int)map[10];
        Expect("<strls>");
        while (Peek("GSO"))
        {
            _at += 3;
            long v = U32();
            long o = _release == 117 ? U32() : (long)U64();
            byte kind = _bytes[_at++];
            int length = (int)U32();
            int textLength = kind == 130 && length > 0 && _bytes[_at + length - 1] == 0 ? length - 1 : length;
            strls[(v, o)] = kind == 130 ? _text.GetString(_bytes, _at, textLength) : $"<{length} bytes>";
            _at += length;
        }

        _at = (int)map[9];
        Expect("<data>");
        ReadData(rows, types, formats, tagged: true, strls);

        _at = (int)map[11];
        Expect("<value_labels>");
        while (Peek("<lbl>"))
        {
            _at += 5;
            int length = (int)U32();
            string name = Fixed(nameLength);
            _at += 3;
            int end = _at + length;
            ValueLabels[name] = LabelTable();
            _at = end;
            Expect("</lbl>");
        }
    }

    // ---- formats 113, 114, 115 ----

    private void ReadOld(IReadOnlyDictionary<string, object?> options)
    {
        _release = _bytes[0];
        if (_release is not (113 or 114 or 115))
        {
            throw new SinewPluginException(_release is >= 102 and < 113
                ? $"Stata format {_release} (before Stata 8) is not supported; save the file again in a newer Stata"
                : "this is not a Stata .dta file");
        }

        _bigEndian = _bytes[1] == 1;
        _text = Latin(options);
        _at = 4;
        int variables = U16();
        long rows = U32();
        _at += 81 + 18;
        var types = new int[variables];
        for (int v = 0; v < variables; v++)
        {
            int t = _bytes[_at++];
            types[v] = t switch
            {
                251 => 65530,
                252 => 65529,
                253 => 65528,
                254 => 65527,
                255 => 65526,
                _ => t, // str1 to str244
            };
        }

        for (int v = 0; v < variables; v++)
        {
            Names.Add(Fixed(33));
        }

        _at += 2 * (variables + 1);
        var formats = new string[variables];
        for (int v = 0; v < variables; v++)
        {
            formats[v] = Fixed(_release == 113 ? 12 : 49);
        }

        for (int v = 0; v < variables; v++)
        {
            LabelSets.Add(Fixed(33));
        }

        for (int v = 0; v < variables; v++)
        {
            VariableLabels.Add(Fixed(81));
        }

        // expansion fields
        while (true)
        {
            byte kind = _bytes[_at++];
            int length = (int)U32();
            if (kind == 0 && length == 0)
            {
                break;
            }

            _at += length;
        }

        ReadData(rows, types, formats, tagged: false, []);

        while (_at + 4 <= _bytes.Length)
        {
            int length = (int)U32();
            if (length <= 0 || _at + 36 + length > _bytes.Length)
            {
                break;
            }

            string name = Fixed(33);
            _at += 3;
            int end = _at + length;
            ValueLabels[name] = LabelTable();
            _at = end;
        }
    }

    private void ReadData(long rows, int[] types, string[] formats, bool tagged, Dictionary<(long, long), string> strls)
    {
        if (rows > int.MaxValue)
        {
            throw new SinewPluginException("the file has more rows than Sinew can hold");
        }

        var columns = types.Select(_ => new object?[rows]).ToArray();
        for (long r = 0; r < rows; r++)
        {
            for (int v = 0; v < types.Length; v++)
            {
                int type = types[v];
                object? value;
                switch (type)
                {
                    case 65530:
                    {
                        sbyte b = (sbyte)_bytes[_at++];
                        value = b > 100 ? null : (decimal)b;
                        break;
                    }

                    case 65529:
                    {
                        short s = (short)U16();
                        value = s > 32740 ? null : (decimal)s;
                        break;
                    }

                    case 65528:
                    {
                        int l = (int)U32();
                        value = l > 2147483620 ? null : (decimal)l;
                        break;
                    }

                    case 65527:
                    {
                        uint bits = U32();
                        float f = BitConverter.UInt32BitsToSingle(bits);
                        value = bits is >= 0x7f000000 and < 0x80000000 ? null : (double)f;
                        break;
                    }

                    case 65526:
                    {
                        ulong bits = U64();
                        double d = BitConverter.UInt64BitsToDouble(bits);
                        value = bits is >= 0x7fe0000000000000 and < 0x8000000000000000 ? null : d;
                        break;
                    }

                    case 32768 when tagged:
                    {
                        long vPart, oPart;
                        if (_release == 117)
                        {
                            vPart = U32();
                            oPart = U32();
                        }
                        else
                        {
                            byte[] eight = _bytes[_at..(_at + 8)];
                            _at += 8;
                            ulong all = _bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(eight) : BinaryPrimitives.ReadUInt64LittleEndian(eight);
                            int vBytes = _release == 118 ? 2 : 3;
                            if (_bigEndian)
                            {
                                vPart = (long)(all >> (64 - vBytes * 8));
                                oPart = (long)(all & ((1UL << (64 - vBytes * 8)) - 1));
                            }
                            else
                            {
                                vPart = (long)(all & ((1UL << (vBytes * 8)) - 1));
                                oPart = (long)(all >> (vBytes * 8));
                            }
                        }

                        value = vPart == 0 && oPart == 0 ? null : strls.TryGetValue((vPart, oPart), out string? s) && s.Length > 0 ? s : null;
                        break;
                    }

                    default:
                    {
                        int width = type;
                        string s = Fixed(width);
                        value = s.Length == 0 ? null : s;
                        break;
                    }
                }

                columns[v][r] = value is null ? null : Dated(value, formats[v]);
            }
        }

        Columns.AddRange(columns);
        if (tagged)
        {
            Expect("</data>");
        }
    }

    private static readonly DateOnly StataEpoch = new(1960, 1, 1);

    /// <summary>%td: days since 1960-01-01; %tc and %tC: milliseconds since then (%tC ignores leap seconds here).</summary>
    private static object? Dated(object value, string format)
    {
        double? number = value switch
        {
            decimal d => (double)d,
            double f => f,
            _ => null,
        };
        if (number is not double n)
        {
            return value;
        }

        string f2 = format.TrimStart('%', '-');
        if (f2.StartsWith("td", StringComparison.Ordinal) || f2.StartsWith('d') && !f2.StartsWith("dc", StringComparison.Ordinal))
        {
            return Math.Abs(n) < 3_000_000 ? StataEpoch.AddDays((int)Math.Floor(n)) : value;
        }

        if (f2.StartsWith("tc", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Abs(n) < 2.5e14 ? StataEpoch.ToDateTime(TimeOnly.MinValue).AddMilliseconds(n) : value;
        }

        return value;
    }

    private Dictionary<int, string> LabelTable()
    {
        int count = (int)U32();
        int textLength = (int)U32();
        var offsets = new int[count];
        var values = new int[count];
        for (int i = 0; i < count; i++)
        {
            offsets[i] = (int)U32();
        }

        for (int i = 0; i < count; i++)
        {
            values[i] = (int)U32();
        }

        int textStart = _at;
        var table = new Dictionary<int, string>();
        for (int i = 0; i < count; i++)
        {
            int start = textStart + offsets[i];
            int end = Array.IndexOf(_bytes, (byte)0, start, textStart + textLength - start);
            table[values[i]] = _text.GetString(_bytes, start, (end < 0 ? textStart + textLength : end) - start);
        }

        _at = textStart + textLength;
        return table;
    }

    private static Encoding Latin(IReadOnlyDictionary<string, object?> options)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Cells.EncodingFrom(options, Encoding.GetEncoding(1252));
    }

    private string Fixed(int length)
    {
        int end = Array.IndexOf(_bytes, (byte)0, _at, length);
        string text = _text.GetString(_bytes, _at, (end < 0 ? _at + length : end) - _at);
        _at += length;
        return text;
    }

    private bool Peek(string tag) => _at + tag.Length <= _bytes.Length && Encoding.ASCII.GetString(_bytes, _at, tag.Length) == tag;

    private void Expect(string tag)
    {
        if (!Peek(tag))
        {
            throw new SinewPluginException($"the file is not a valid .dta file: expected {tag} at byte {_at}");
        }

        _at += tag.Length;
    }

    private int U16()
    {
        var span = _bytes.AsSpan(_at, 2);
        _at += 2;
        return _bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(span) : BinaryPrimitives.ReadUInt16LittleEndian(span);
    }

    private uint U32()
    {
        var span = _bytes.AsSpan(_at, 4);
        _at += 4;
        return _bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(span) : BinaryPrimitives.ReadUInt32LittleEndian(span);
    }

    private ulong U64()
    {
        var span = _bytes.AsSpan(_at, 8);
        _at += 8;
        return _bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(span) : BinaryPrimitives.ReadUInt64LittleEndian(span);
    }
}
