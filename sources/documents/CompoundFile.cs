using System.Buffers.Binary;
using System.Text;

namespace SinewPlugins.Documents;

/// <summary>
/// Writes an OLE compound file, the small file system inside every old Office file: named streams kept in sectors
/// of 512 bytes, with a table that chains the sectors of each.
/// </summary>
public static class CompoundFile
{
    private const int Sector = 512;
    private const uint Free = 0xFFFFFFFF, End = 0xFFFFFFFE, FatSector = 0xFFFFFFFD, DifatSector = 0xFFFFFFFC;

    /// <summary>The file with these streams. Each is filled up to 4096 bytes, below which it would go elsewhere.</summary>
    public static byte[] Write(Guid kind, IEnumerable<(string Name, byte[] Data)> streams)
    {
        var parts = streams.Select(s => (s.Name, Data: s.Data.Length >= 4096 ? s.Data : [.. s.Data, .. new byte[4096 - s.Data.Length]]))
            // the directory is a search tree, ordered by the length of the names and then by their letters
            .OrderBy(s => s.Name.Length).ThenBy(s => s.Name.ToUpperInvariant(), StringComparer.Ordinal).ToList();
        int Sectors(int bytes) => (bytes + Sector - 1) / Sector;

        int directory = Sectors((parts.Count + 1) * 128);
        int content = parts.Sum(p => Sectors(p.Data.Length)) + directory;
        int fat = 0, difat = 0;
        while (true)
        {
            int neededDifat = Math.Max(0, (fat - 109 + 126) / 127);
            int neededFat = (content + fat + neededDifat + 127) / 128;
            if (neededFat == fat && neededDifat == difat)
            {
                break;
            }

            (fat, difat) = (neededFat, neededDifat);
        }

        var table = new uint[fat * 128];
        Array.Fill(table, Free);
        var file = new byte[(1 + content + fat + difat) * Sector];
        int next = 0;
        int Place(ReadOnlySpan<byte> data)
        {
            int first = next, count = Sectors(data.Length);
            data.CopyTo(file.AsSpan((1 + first) * Sector));
            for (int i = 0; i < count; i++)
            {
                table[next++] = i == count - 1 ? End : (uint)next;
            }

            return first;
        }

        var starts = parts.Select(p => Place(p.Data)).ToList();

        // the root, then each stream; the streams hang under the root as a balanced tree
        var entries = new byte[directory * Sector];
        void Entry(int index, string name, byte type, uint left, uint right, uint child, uint start, int size, bool black)
        {
            var e = entries.AsSpan(index * 128, 128);
            Encoding.Unicode.GetBytes(name).CopyTo(e);
            BinaryPrimitives.WriteUInt16LittleEndian(e[64..], (ushort)(name.Length == 0 ? 0 : name.Length * 2 + 2));
            e[66] = type;
            e[67] = (byte)(black ? 1 : 0);
            BinaryPrimitives.WriteUInt32LittleEndian(e[68..], left);
            BinaryPrimitives.WriteUInt32LittleEndian(e[72..], right);
            BinaryPrimitives.WriteUInt32LittleEndian(e[76..], child);
            BinaryPrimitives.WriteUInt32LittleEndian(e[116..], start);
            BinaryPrimitives.WriteInt32LittleEndian(e[120..], size);
        }

        int depth = 0;
        while ((1 << (depth + 1)) - 1 <= parts.Count)
        {
            depth++; // levels that are full
        }

        uint Tree(int from, int to, int level)
        {
            if (from >= to)
            {
                return Free;
            }

            int middle = (from + to) / 2;
            uint left = Tree(from, middle, level + 1), right = Tree(middle + 1, to, level + 1);
            Entry(middle + 1, parts[middle].Name, 2, left, right, Free, (uint)starts[middle], parts[middle].Data.Length, black: level < depth);
            return (uint)(middle + 1);
        }

        uint root = Tree(0, parts.Count, 0);
        Entry(0, "Root Entry", 5, Free, Free, root, End, 0, black: true);
        kind.TryWriteBytes(entries.AsSpan(80));
        for (int i = parts.Count + 1; i < directory * 4; i++)
        {
            Entry(i, "", 0, Free, Free, Free, 0, 0, black: false);
        }

        int directoryStart = Place(entries);
        int fatStart = next;
        for (int i = 0; i < fat; i++)
        {
            table[next++] = FatSector;
        }

        int difatStart = next;
        for (int i = 0; i < difat; i++)
        {
            table[next++] = DifatSector;
        }

        void U32(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at), value);
        void U16(int at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at), value);
        for (int i = 0; i < table.Length; i++)
        {
            U32((1 + fatStart) * Sector + i * 4, table[i]);
        }

        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(file, 0);
        U16(24, 0x3E);
        U16(26, 3);
        U16(28, 0xFFFE);
        U16(30, 9); // sectors of 2⁹ bytes
        U16(32, 6);
        U32(44, (uint)fat);
        U32(48, (uint)directoryStart);
        U32(56, 4096);
        U32(60, End);
        U32(68, difat > 0 ? (uint)difatStart : End);
        U32(72, (uint)difat);
        for (int i = 0; i < 109; i++)
        {
            U32(76 + i * 4, i < fat ? (uint)(fatStart + i) : Free);
        }

        for (int d = 0; d < difat; d++)
        {
            int at = (1 + difatStart + d) * Sector;
            for (int i = 0; i < 127; i++)
            {
                int sector = 109 + d * 127 + i;
                U32(at + i * 4, sector < fat ? (uint)(fatStart + sector) : Free);
            }

            U32(at + 508, d < difat - 1 ? (uint)(difatStart + d + 1) : End);
        }

        return file;
    }
}
