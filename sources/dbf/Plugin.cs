using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using BarPos.Sinew.Sdk;
using SinewPlugins.Common;

namespace SinewPlugins.Dbf;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "dbf";

    public void Register(IPluginRegistry registry) => registry.AddReader(new DbfReader());
}

/// <summary>
/// <c>read dbf "customers.dbf"</c>: dBase III/IV, FoxPro and Visual FoxPro tables. Memo fields are read from
/// the .dbt or .fpt file next to the table. Deleted rows are left out unless <c>with { deleted: true }</c>,
/// which adds a deleted column. Text uses the code page the file names; <c>with { encoding: "windows-1250" }</c>
/// overrides it.
/// </summary>
public sealed class DbfReader : IReader
{
    public string Format => "dbf";

    private sealed record Field(string Name, char Type, int Offset, int Length, int Decimals);

    public SinewTable Read(string source, IReadOnlyDictionary<string, object?> options)
    {
        Cells.OnlyOptions(options, "dbf", "encoding", "deleted");
        if (!File.Exists(source))
        {
            throw new SinewPluginException($"file not found: {source}");
        }

        bool keepDeleted = Cells.Option(options, "deleted", false, "true or false");
        byte[] bytes = File.ReadAllBytes(source);
        if (bytes.Length < 33)
        {
            throw new SinewPluginException($"{Path.GetFileName(source)} is too short to be a .dbf table");
        }

        byte version = bytes[0];
        bool visualFoxPro = version is 0x30 or 0x31 or 0x32;
        int records = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
        int recordLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10));
        if (headerLength > bytes.Length || recordLength < 1 || records < 0)
        {
            throw new SinewPluginException($"{Path.GetFileName(source)} does not look like a .dbf table");
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Cells.EncodingFrom(options, CodePage(bytes[29]));
        var fields = new List<Field>();
        int offset = 1;
        for (int at = 32; at + 32 <= headerLength && bytes[at] != 0x0D; at += 32)
        {
            // dBase stores names in capitals and compares them without case: Sinew code reads them in lower case
            string name = Encoding.ASCII.GetString(bytes, at, 11).Split('\0')[0].Trim().ToLowerInvariant();
            char type = (char)bytes[at + 11];
            int length = bytes[at + 16];
            int decimals = bytes[at + 17];
            if (type == 'C' && !visualFoxPro)
            {
                length += decimals << 8; // Clipper and FoxPro: long character fields
                decimals = 0;
            }

            fields.Add(new Field(name, type, offset, length, decimals));
            offset += length;
        }

        var memo = Memo.Open(source, version);
        var shown = fields.Where(f => f.Type != '0' && !f.Name.Equals("_nullflags", StringComparison.OrdinalIgnoreCase)).ToList();
        var columns = shown.Select(_ => new List<object?>()).ToList();
        var deleted = new List<object?>();
        for (int r = 0; r < records; r++)
        {
            int start = headerLength + r * recordLength;
            if (start + recordLength > bytes.Length || bytes[start] == 0x1A)
            {
                break;
            }

            bool isDeleted = bytes[start] == (byte)'*';
            if (isDeleted && !keepDeleted)
            {
                continue;
            }

            deleted.Add(isDeleted);
            for (int c = 0; c < shown.Count; c++)
            {
                var field = shown[c];
                columns[c].Add(Value(bytes.AsSpan(start + field.Offset, field.Length), field, encoding, memo));
            }
        }

        var names = shown.Select(f => f.Name).ToList();
        var data = columns.Select(c => (IReadOnlyList<object?>)c).ToList();
        if (keepDeleted)
        {
            names.Add("deleted");
            data.Add(deleted);
        }

        return Cells.Table(names, data);
    }

    private static object? Value(ReadOnlySpan<byte> raw, Field field, Encoding encoding, Memo? memo)
    {
        switch (field.Type)
        {
            case 'C':
            {
                string text = encoding.GetString(raw).TrimEnd(' ', '\0');
                return text.Length == 0 ? null : text;
            }

            case 'N' or 'F':
            {
                string text = Encoding.ASCII.GetString(raw).Trim(' ', '\0');
                if (text.Length == 0 || text.All(ch => ch == '*'))
                {
                    return null;
                }

                return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal n) ? n : null;
            }

            case 'D':
            {
                string text = Encoding.ASCII.GetString(raw).Trim(' ', '\0');
                return text.Length == 8 && DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && text != "00000000"
                    ? date
                    : null;
            }

            case 'L':
                return (char)raw[0] switch
                {
                    'T' or 't' or 'Y' or 'y' => true,
                    'F' or 'f' or 'N' or 'n' => false,
                    _ => null,
                };

            case 'I' when raw.Length == 4:
                return (decimal)BinaryPrimitives.ReadInt32LittleEndian(raw);

            case '+' when raw.Length == 4: // dBase 7 autoincrement
                return (decimal)(BinaryPrimitives.ReadInt32BigEndian(raw) ^ int.MinValue);

            case 'Y' when raw.Length == 8:
                return BinaryPrimitives.ReadInt64LittleEndian(raw) / 10000m;

            case 'B' when raw.Length == 8 && memo?.Kind != Memo.Format.Dbt: // Visual FoxPro double
            case 'O' when raw.Length == 8:
            {
                double value = BinaryPrimitives.ReadDoubleLittleEndian(raw);
                return field.Decimals > 0 && Math.Abs(value) < 7.9e27 ? Math.Round((decimal)value, field.Decimals) : value;
            }

            case 'T' or '@' when raw.Length == 8:
            {
                int julian = BinaryPrimitives.ReadInt32LittleEndian(raw);
                int millis = BinaryPrimitives.ReadInt32LittleEndian(raw[4..]);
                if (julian == 0)
                {
                    return null;
                }

                // Julian day 2440588 is 1970-01-01
                return DateTime.UnixEpoch.AddDays(julian - 2440588).AddMilliseconds(millis);
            }

            case 'M' or 'G' or 'B' or 'P' or 'W':
            {
                if (memo is null)
                {
                    return null;
                }

                int block = raw.Length == 4
                    ? BinaryPrimitives.ReadInt32LittleEndian(raw)
                    : int.TryParse(Encoding.ASCII.GetString(raw).Trim(' ', '\0'), NumberStyles.None, CultureInfo.InvariantCulture, out int b) ? b : 0;
                return block <= 0 ? null : field.Type == 'M' ? memo.Text(block, encoding) : $"<{memo.Length(block)} bytes>";
            }

            default:
            {
                string text = encoding.GetString(raw).Trim(' ', '\0');
                return text.Length == 0 ? null : text;
            }
        }
    }

    /// <summary>The code page from the language driver byte of the header; Windows-1252 when it names none.</summary>
    private static Encoding CodePage(byte driver)
    {
        int page = driver switch
        {
            0x01 => 437,
            0x02 => 850,
            0x03 => 1252,
            0x04 => 10000,
            0x64 => 852,
            0x65 => 866,
            0x66 => 865,
            0x67 => 861,
            0x6A => 737,
            0x6B => 857,
            0x78 => 950,
            0x79 => 949,
            0x7A => 936,
            0x7B => 932,
            0x7C => 874,
            0x7D => 1255,
            0x7E => 1256,
            0x96 => 10007,
            0x97 => 10029,
            0x98 => 10006,
            0xC8 => 1250,
            0xC9 => 1251,
            0xCA => 1254,
            0xCB => 1253,
            0xCC => 1257,
            _ => 1252,
        };
        return Encoding.GetEncoding(page);
    }

    /// <summary>The memo file next to a table: .dbt (dBase) or .fpt (FoxPro).</summary>
    private sealed class Memo
    {
        public enum Format
        {
            Dbt,
            DbtIV,
            Fpt,
        }

        private readonly byte[] _bytes;
        private readonly int _blockSize;

        private Memo(byte[] bytes, Format kind, int blockSize)
        {
            _bytes = bytes;
            Kind = kind;
            _blockSize = blockSize;
        }

        public Format Kind { get; }

        public static Memo? Open(string table, byte version)
        {
            string? path = new[] { ".fpt", ".FPT", ".dbt", ".DBT" }.Select(e => Path.ChangeExtension(table, e)).FirstOrDefault(File.Exists);
            if (path is null)
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < 512)
            {
                return null;
            }

            if (path.EndsWith(".fpt", StringComparison.OrdinalIgnoreCase))
            {
                int size = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(6));
                return new Memo(bytes, Format.Fpt, size == 0 ? 64 : size);
            }

            if (version == 0x83)
            {
                return new Memo(bytes, Format.Dbt, 512);
            }

            int blockSize = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(20));
            return new Memo(bytes, Format.DbtIV, blockSize == 0 ? 512 : blockSize);
        }

        public int Length(int block) => Data(block).Length;

        public string? Text(int block, Encoding encoding)
        {
            string text = encoding.GetString(Data(block)).TrimEnd('\0', ' ', '\x1A');
            return text.Length == 0 ? null : text;
        }

        private ReadOnlySpan<byte> Data(int block)
        {
            long start = (long)block * _blockSize;
            if (start >= _bytes.Length)
            {
                return [];
            }

            var rest = _bytes.AsSpan((int)start);
            switch (Kind)
            {
                case Format.Fpt when rest.Length >= 8:
                {
                    int length = BinaryPrimitives.ReadInt32BigEndian(rest[4..]);
                    return rest.Slice(8, Math.Clamp(length, 0, rest.Length - 8));
                }

                case Format.DbtIV when rest.Length >= 8 && rest[0] == 0xFF && rest[1] == 0xFF:
                {
                    int length = BinaryPrimitives.ReadInt32LittleEndian(rest[4..]) - 8;
                    return rest.Slice(8, Math.Clamp(length, 0, rest.Length - 8));
                }

                default:
                {
                    int end = rest.IndexOf((byte)0x1A);
                    return end < 0 ? rest : rest[..end];
                }
            }
        }
    }
}
